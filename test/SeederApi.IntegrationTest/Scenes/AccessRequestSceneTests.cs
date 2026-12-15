using Bit.Core.Enums;
using Bit.Infrastructure.EntityFramework.Pam.Models;
using Bit.Pam.Enums;
using Bit.Seeder.Options;
using Bit.Seeder.Scenes;
using Bit.SeederApi.IntegrationTest.Fixtures;
using Bit.SeederApi.IntegrationTest.Fixtures.Hosts;
using Microsoft.EntityFrameworkCore;
using Xunit;
using AutoState = Bit.Seeder.Scenes.OrganizationAutoApprovedAccessRequestScene.ApprovalRequestState;
using HumanState = Bit.Seeder.Scenes.OrganizationHumanApprovalAccessRequestScene.ApprovalRequestState;

namespace Bit.SeederApi.IntegrationTest.Scenes;

/// <summary>
/// Checks each seeded state by the status the server derives from the request, decision and lease rows the real EF
/// repositories persist.
/// </summary>
public class AccessRequestSceneTests : IClassFixture<InPlaySeederApiApplicationFactory>
{
    private readonly InPlaySeederApiApplicationFactory _factory;

    public AccessRequestSceneTests(InPlaySeederApiApplicationFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData(HumanState.Pending, AccessRequestStatus.Pending, null, 0)]
    [InlineData(HumanState.Approved, AccessRequestStatus.Approved, null, 1)]
    [InlineData(HumanState.Denied, AccessRequestStatus.Denied, null, 1)]
    [InlineData(HumanState.Cancelled, AccessRequestStatus.Cancelled, null, 0)]
    [InlineData(HumanState.Started, AccessRequestStatus.Approved, AccessLeaseStatus.Active, 1)]
    [InlineData(HumanState.Revoked, AccessRequestStatus.Approved, AccessLeaseStatus.Revoked, 2)]
    public async Task HumanApprovalScene_LeavesRequestInStateDecidedByApprover(
        HumanState state, AccessRequestStatus expectedStatus, AccessLeaseStatus? expectedLeaseStatus,
        int expectedDecisions)
    {
        var playId = Guid.NewGuid().ToString();
        var fixture = await SeedGovernedCipherAsync(playId, requireHumanApproval: true);

        var result = await _factory.PostSceneAsync(playId, nameof(OrganizationHumanApprovalAccessRequestScene),
            new OrganizationHumanApprovalAccessRequestScene.Request
            {
                OrganizationId = fixture.Organization.OrganizationId,
                CollectionId = fixture.CollectionId,
                CipherId = fixture.CipherId,
                RequesterUserId = fixture.Requester.UserId,
                SceneExitState = state,
                ApproverUserId = fixture.Organization.Owner.UserId
            });

        var requestId = result.GetProperty("accessRequestId").GetGuid();
        Assert.Equal((expectedStatus, expectedLeaseStatus), await _factory.Data.GetAccessRequestStatusAsync(requestId));
        var decisions = await GetAccessDecisionsAsync(requestId);
        Assert.Equal(expectedDecisions, decisions.Count);
        Assert.All(decisions, d => Assert.Equal(AccessDeciderKind.Human, d.DeciderKind));
    }

    [Theory]
    [InlineData(AutoState.Approved, AccessRequestStatus.Approved, null, 1)]
    [InlineData(AutoState.Cancelled, AccessRequestStatus.Cancelled, null, 1)]
    [InlineData(AutoState.Started, AccessRequestStatus.Approved, AccessLeaseStatus.Active, 1)]
    [InlineData(AutoState.Revoked, AccessRequestStatus.Approved, AccessLeaseStatus.Revoked, 2)]
    public async Task AutoApprovedScene_LeavesRequestInStateApprovedAutomatically(
        AutoState state, AccessRequestStatus expectedStatus, AccessLeaseStatus? expectedLeaseStatus,
        int expectedDecisions)
    {
        var playId = Guid.NewGuid().ToString();
        var fixture = await SeedGovernedCipherAsync(playId, requireHumanApproval: false);

        var result = await _factory.PostSceneAsync(playId, nameof(OrganizationAutoApprovedAccessRequestScene),
            new OrganizationAutoApprovedAccessRequestScene.Request
            {
                OrganizationId = fixture.Organization.OrganizationId,
                CollectionId = fixture.CollectionId,
                CipherId = fixture.CipherId,
                RequesterUserId = fixture.Requester.UserId,
                SceneExitState = state,
                ApproverUserId = fixture.Organization.Owner.UserId
            });

        var requestId = result.GetProperty("accessRequestId").GetGuid();
        Assert.Equal((expectedStatus, expectedLeaseStatus), await _factory.Data.GetAccessRequestStatusAsync(requestId));
        var decisions = await GetAccessDecisionsAsync(requestId);
        Assert.Equal(expectedDecisions, decisions.Count);
        Assert.Single(decisions, d => d.DeciderKind == AccessDeciderKind.Automatic);
    }

    private sealed record GovernedCipher(
        SeededOrganization Organization, SeededUser Requester, Guid CollectionId, Guid CipherId);

    /// <summary>
    /// A PAM organization whose confirmed member reaches a login through a rule-governed collection. The owner manages
    /// the collection and is the approver.
    /// </summary>
    private async Task<GovernedCipher> SeedGovernedCipherAsync(string playId, bool requireHumanApproval)
    {
        var organization = await _factory.SeedOrganizationAsync(playId, new OrganizationOverrides { UsePam = true });
        var requester = await _factory.SeedUserAsync(playId);
        var member = await _factory.PostSceneAsync(playId, nameof(OrganizationUserScene),
            new OrganizationUserScene.Request
            {
                UserId = requester.UserId,
                OrganizationId = organization.OrganizationId,
                OrganizationKeyB64 = organization.OrganizationKeyB64,
                OrganizationUserType = OrganizationUserType.User,
                OrganizationUserStatusType = OrganizationUserStatusType.Confirmed
            });

        var collection = await _factory.PostSceneAsync(playId, nameof(OrganizationCollectionScene),
            new OrganizationCollectionScene.Request
            {
                OrganizationId = organization.OrganizationId,
                OrganizationKeyB64 = organization.OrganizationKeyB64,
                Name = "Governed",
                Users =
                [
                    new OrganizationCollectionScene.AccessSelectionRequest
                    {
                        Id = member.GetProperty("organizationUserId").GetGuid()
                    },
                    new OrganizationCollectionScene.AccessSelectionRequest
                    {
                        Id = organization.OrganizationUserId,
                        Manage = true
                    }
                ]
            });
        var collectionId = collection.GetProperty("collectionId").GetGuid();

        await _factory.PostSceneAsync(playId, nameof(OrganizationAccessRuleScene), new OrganizationAccessRuleScene.Request
        {
            OrganizationId = organization.OrganizationId,
            Name = "Rule",
            CollectionIds = [collectionId],
            RequireHumanApproval = requireHumanApproval
        });

        var cipher = await _factory.PostSceneAsync(playId, nameof(OrganizationLoginCipherScene),
            new OrganizationLoginCipherScene.Request
            {
                UserId = organization.Owner.UserId,
                OrganizationId = organization.OrganizationId,
                OrganizationKeyB64 = organization.OrganizationKeyB64,
                Name = "Production database",
                CollectionIds = [collectionId]
            });

        return new GovernedCipher(organization, requester, collectionId, cipher.GetProperty("cipherId").GetGuid());
    }

    private Task<List<AccessDecision>> GetAccessDecisionsAsync(Guid accessRequestId) =>
        _factory.Data.ReadAsync(db =>
            db.AccessDecisions.Where(d => d.AccessRequestId == accessRequestId).ToListAsync());
}
