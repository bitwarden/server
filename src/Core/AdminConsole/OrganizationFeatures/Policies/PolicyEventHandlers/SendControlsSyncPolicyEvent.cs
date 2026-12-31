using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.Models.Data.Organizations.Policies;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.Models;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.PolicyRequirements;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.PolicyUpdateEvents.Interfaces;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.Services;
using Bit.Core.Tools.Entities;
using Bit.Core.Tools.Enums;
using Bit.Core.Tools.Repositories;
using Bit.Core.Tools.Services;

namespace Bit.Core.AdminConsole.OrganizationFeatures.Policies.PolicyEventHandlers;

/// <summary>
/// When the pm-31885-send-controls flag is active, syncs changes to the SendControls policy
/// back into the legacy DisableSend and SendOptions policy rows, enabling safe rollback.
/// </summary>
public class SendControlsSyncPolicyEvent(
    IPolicyRepository policyRepository,
    TimeProvider timeProvider,
    ISendRepository sendRepository,
    IPolicyRequirementQuery policyRequirementQuery,
    IEventService eventService) : IOnPolicyPostUpdateEvent, IPolicyValidationEvent
{
    public PolicyType Type => PolicyType.SendControls;

    public async Task ExecutePostUpsertSideEffectAsync(
        SavePolicyModel policyRequest,
        Policy postUpsertedPolicyState,
        Policy? previousPolicyState)
    {
        var sendControlsPolicyData =
            postUpsertedPolicyState.GetDataModel<SendControlsPolicyData>();

        await UpsertLegacyPolicyAsync<SendControlsPolicyData>(
            postUpsertedPolicyState.OrganizationId,
            PolicyType.DisableSend,
            enabled: postUpsertedPolicyState.Enabled && sendControlsPolicyData.DisableSend,
            policyData: null);

        var sendOptionsData = new SendOptionsPolicyData { DisableHideEmail = sendControlsPolicyData.DisableHideEmail };
        await UpsertLegacyPolicyAsync(
            postUpsertedPolicyState.OrganizationId,
            PolicyType.SendOptions,
            enabled: postUpsertedPolicyState.Enabled && sendControlsPolicyData.DisableHideEmail,
            policyData: sendOptionsData);

        await UpdateSendsByPolicyAsync(postUpsertedPolicyState);
    }

    private async Task UpsertLegacyPolicyAsync<T>(
        Guid organizationId,
        PolicyType type,
        bool enabled,
        T? policyData) where T : IPolicyDataModel, new()
    {
        var existing = await policyRepository.GetByOrganizationIdTypeAsync(organizationId, type);

        // Leave Id as default(Guid) for new policies so UpsertAsync routes to CreateAsync;
        // pre-assigning an Id causes UpsertAsync to attempt an UPDATE that silently affects 0 rows.
        var policy = existing ?? new Policy { OrganizationId = organizationId, Type = type, };

        policy.Enabled = enabled;
        if (policyData != null)
        {
            policy.SetDataModel(policyData);
        }
        policy.RevisionDate = timeProvider.GetUtcNow().UtcDateTime;

        await policyRepository.UpsertAsync(policy);
    }

    public Task<string> ValidateAsync(SavePolicyModel policyRequest, Policy? currentPolicy)
    {
        var dataModel = policyRequest.PolicyUpdate.GetDataModel<SendControlsPolicyData>();
        if (dataModel.AllowedDomains is not null && dataModel.WhoCanAccess != SendWhoCanAccessType.SpecificPeople)
        {
            return Task.FromResult("Allowed domains can only be set when the required access type is set to specific people");
        }
        return Task.FromResult(string.Empty);
    }

    // Enable or disable the Sends of an org's members based on whether they comply with each owner's
    // effective Send Controls requirement. A member of several orgs is bound by the combination of all of
    // their orgs' policies, so judging their Sends against only the saving org's policy would let each
    // org's sweep reverse the other's decision.
    private async Task UpdateSendsByPolicyAsync(Policy postUpsertedPolicyState)
    {
        var orgSendIds = await sendRepository.GetIdsByOrganizationIdAsync(postUpsertedPolicyState.OrganizationId);
        foreach (var sendIdsChunk in orgSendIds.Chunk(50))
        {
            var sendsChunk = (await sendRepository.GetManyByIdsAsync(sendIdsChunk))
                .Where(s => s.UserId.HasValue)
                .ToList();

            // The requirement is built from the stored policies, which already include the policy just saved,
            // and it exempts owners and admins from the policies of the orgs they administer.
            var requirementsByUserId = (await policyRequirementQuery.GetAsync<SendControlsPolicyRequirement>(
                    sendsChunk.Select(s => s.UserId!.Value).Distinct()))
                .ToDictionary(r => r.UserId, r => r.Requirement);

            var toDisable = sendsChunk
                .Where(s => !s.Disabled && postUpsertedPolicyState.Enabled && SendIsNonCompliant(s, requirementsByUserId[s.UserId!.Value]))
                .ToList();
            // Re-enables any compliant disabled Send, including ones the owner disabled themselves,
            // because a Send does not record why it was disabled.
            var toEnable = sendsChunk
                .Where(s => s.Disabled && !SendIsNonCompliant(s, requirementsByUserId[s.UserId!.Value]))
                .ToList();

            // Events are logged under the saving org even when another org's policy is what makes a Send
            // non-compliant, because the sweep applies the owner's combined rules.
            await UpdateAndLogSendsAsync(toEnable, disabled: false, EventType.Send_PolicyEnabled, postUpsertedPolicyState.OrganizationId);
            await UpdateAndLogSendsAsync(toDisable, disabled: true, EventType.Send_PolicyDisabled, postUpsertedPolicyState.OrganizationId);
        }
    }

    private async Task UpdateAndLogSendsAsync(List<Send> sends, bool disabled, EventType eventType, Guid organizationId)
    {
        if (sends.Count == 0)
        {
            return;
        }

        await sendRepository.UpdateManyDisabledAsync(sends.Select(s => s.Id).ToList(), disabled);
        await eventService.LogSendEventsAsync(sends.Select(s => (s, eventType)), organizationId);
    }

    private static bool SendIsNonCompliant(Send send, SendControlsPolicyRequirement requirement)
    {
        if (requirement.DisableSend)
        {
            return true;
        }
        if (requirement.DisableHideEmail && (send.HideEmail ?? false))
        {
            return true;
        }
        if (requirement.WhoCanAccess == SendWhoCanAccessType.PasswordProtected
            && send.AuthType != AuthType.Password)
        {
            return true;
        }
        if (requirement.WhoCanAccess == SendWhoCanAccessType.SpecificPeople)
        {
            if (send.AuthType != AuthType.Email)
            {
                return true;
            }
            try
            {
                if (requirement.AllowedDomains != null && !SendValidationService.SendAllEmailsHaveAllowedDomains(send.Emails, requirement.AllowedDomains))
                {
                    return true;
                }
            }
            catch (BadRequestException)
            {
                // Send data not sent from our clients may not have validation guaranteeing their
                // emails field contains valid email addresses. We can't verify such a Send against
                // the allowed-domains list, so treat it as non-compliant and disable it rather than
                // aborting the org-wide sweep.
                return true;
            }
        }
        if (requirement.AllowedSendTypes != null && !requirement.AllowedSendTypes.Contains(send.Type))
        {
            return true;
        }
        // We allow for up to a minute of skew in the difference between the deletion date and the creation date
        if (requirement.DeletionHours.HasValue && (send.DeletionDate.AddMinutes(-1) - send.CreationDate).TotalHours > requirement.DeletionHours.Value)
        {
            return true;
        }
        return false;
    }
}
