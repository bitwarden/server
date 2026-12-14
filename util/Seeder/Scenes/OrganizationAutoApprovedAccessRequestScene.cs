using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Bit.Core.Repositories;
using Bit.Core.Vault.Repositories;
using Bit.Pam.Enums;
using Bit.Pam.Repositories;
using Bit.Seeder.Extensions;
using Bit.Seeder.Factories;
using Bit.Seeder.Services;

namespace Bit.Seeder.Scenes;

/// <summary>
/// Seeds a PAM access request on the automatic path: approved on submit, with an automatic decision and no approver.
/// Use it with a collection whose access rule has no <c>human_approval</c> condition.
/// </summary>
public class OrganizationAutoApprovedAccessRequestScene(
    IOrganizationRepository organizationRepository,
    IOrganizationUserRepository organizationUserRepository,
    ICollectionRepository collectionRepository,
    ICipherRepository cipherRepository,
    IAccessRuleRepository accessRuleRepository,
    IAccessRequestRepository accessRequestRepository,
    IAccessLeaseRepository accessLeaseRepository,
    IManglerService manglerService)
    : IScene<OrganizationAutoApprovedAccessRequestScene.Request, OrganizationAutoApprovedAccessRequestScene.Result>
{
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum ApprovalRequestState
    {
        Approved,
        Cancelled,
        Started,
        Revoked,
    }

    public class Request
    {
        [Required]
        public required Guid OrganizationId { get; set; }
        [Required]
        public required Guid CollectionId { get; set; }
        [Required]
        public required Guid CipherId { get; set; }
        [Required]
        public required Guid RequesterUserId { get; set; }
        [Required]
        public required ApprovalRequestState SceneExitState { get; set; }
        public Guid? ApproverUserId { get; set; }
        public string? Reason { get; set; }
        public string? DecisionComment { get; set; }
        public int DurationSeconds { get; set; } = 3600;
    }

    public class Result
    {
        public required Guid AccessRequestId { get; init; }
        public Guid? AccessLeaseId { get; init; }
    }

    public async Task<SceneResult<Result>> SeedAsync(Request request)
    {
        var collection = (await organizationRepository.GetDistinctCollectionsOrThrowAsync(
            collectionRepository, request.OrganizationId, [request.CollectionId])).Single();
        await cipherRepository.GetCipherOrThrowAsync(request.CipherId);
        await organizationUserRepository.ThrowIfUserNotConfirmedOrRevokedMemberOfOrganizationAsync(
            request.RequesterUserId, request.OrganizationId);

        Guid? approverId = null;
        if (request.SceneExitState == ApprovalRequestState.Revoked)
        {
            approverId = request.ApproverUserId
                ?? throw new InvalidOperationException("approverUserId is required to seed a Revoked request.");
            await organizationUserRepository.ThrowIfUserNotConfirmedOrRevokedMemberOfOrganizationAsync(
                approverId.Value, request.OrganizationId);
        }

        var rule = await accessRuleRepository.GetByIdAsync(collection.AccessRuleId
            ?? throw new InvalidOperationException($"Collection {collection.Id} is not governed by an access rule."))
            ?? throw new InvalidOperationException($"Access rule {collection.AccessRuleId} not found.");

        var now = DateTime.UtcNow;
        var accessRequest = AccessRequestSeeder.CreateRequest(request.OrganizationId, collection.Id, request.CipherId,
            request.RequesterUserId, rule.Id, now, now.AddSeconds(request.DurationSeconds), request.Reason, now,
            AccessRequestAction.Approved);
        var created = await accessRequestRepository.CreateAutoApprovedAsync(accessRequest,
            AccessRequestSeeder.CreateAutomaticApproval(accessRequest.Id,
                AccessRequestSeeder.AutomatedConditionKind(rule.Conditions), now));
        if (created != AccessRequestCreateOutcome.Created)
        {
            throw new InvalidOperationException($"Could not seed the access request: {created}.");
        }

        if (request.SceneExitState == ApprovalRequestState.Cancelled &&
            !await accessRequestRepository.CancelAsync(accessRequest.Id, now))
        {
            throw new InvalidOperationException($"Could not cancel access request {accessRequest.Id}.");
        }

        Guid? leaseId = null;
        if (request.SceneExitState is ApprovalRequestState.Started or ApprovalRequestState.Revoked)
        {
            var lease = AccessRequestSeeder.CreateLease(accessRequest, now);
            var minted = await accessLeaseRepository.CreateFromApprovedRequestAsync(lease, now, rule.SingleActiveLease);
            if (minted != AccessLeaseMintOutcome.Minted)
            {
                throw new InvalidOperationException($"Could not start access request {accessRequest.Id}: {minted}.");
            }

            leaseId = lease.Id;

            if (request.SceneExitState == ApprovalRequestState.Revoked)
            {
                await accessLeaseRepository.RevokeAsync(lease, AccessLeaseAction.Revoked,
                    AccessRequestSeeder.CreateHumanDecision(accessRequest.Id, approverId!.Value,
                        AccessDecisionVerdict.Deny, request.DecisionComment, now),
                    now);

                // The revoke does nothing once the window has lapsed, so confirm it took.
                if ((await accessLeaseRepository.GetByIdAsync(lease.Id))?.Action != AccessLeaseAction.Revoked)
                {
                    throw new InvalidOperationException($"Could not revoke lease {lease.Id}.");
                }
            }
        }

        return new SceneResult<Result>(
            result: new Result { AccessRequestId = accessRequest.Id, AccessLeaseId = leaseId },
            mangleMap: manglerService.GetMangleMap());
    }
}
