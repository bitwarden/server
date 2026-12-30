using System.Text.Json;
using Bit.Pam.Entities;
using Bit.Pam.Enums;

namespace Bit.Seeder.Factories;

/// <summary>
/// Builds the PAM access request, decision and lease rows in the shapes the Pam commands write them, which live in
/// bitwarden_license and cannot be referenced from the Seeder.
/// </summary>
internal static class AccessRequestSeeder
{
    private const string _humanApprovalKind = "human_approval";
    private const string _ipAllowlistKind = "ip_allowlist";

    /// <summary>
    /// A request with no action recorded. <see cref="AccessRequestAction.Approved"/> builds the automatic path's
    /// row, stamped with <paramref name="now"/>.
    /// </summary>
    internal static AccessRequest CreateRequest(
        Guid organizationId,
        Guid collectionId,
        Guid cipherId,
        Guid requesterId,
        Guid ruleId,
        DateTime notBefore,
        DateTime notAfter,
        string? reason,
        DateTime now,
        AccessRequestAction action = AccessRequestAction.None)
    {
        var request = new AccessRequest
        {
            OrganizationId = organizationId,
            CollectionId = collectionId,
            CipherId = cipherId,
            RequesterId = requesterId,
            RuleId = ruleId,
            NotBefore = notBefore,
            NotAfter = notAfter,
            Reason = string.IsNullOrWhiteSpace(reason) ? null : reason,
            Action = action,
            CreationDate = now,
            ActionDate = action == AccessRequestAction.None ? null : now,
        };
        request.SetNewId();
        return request;
    }

    internal static AccessDecision CreateAutomaticApproval(Guid accessRequestId, AccessConditionKind? conditionKind,
        DateTime now)
        => CreateDecision(accessRequestId, AccessDeciderKind.Automatic, approverId: null, conditionKind,
            AccessDecisionVerdict.Approve, comment: null, now);

    internal static AccessDecision CreateHumanDecision(Guid accessRequestId, Guid approverId,
        AccessDecisionVerdict verdict, string? comment, DateTime now)
        => CreateDecision(accessRequestId, AccessDeciderKind.Human, approverId, conditionKind: null, verdict,
            comment, now);

    /// <summary>
    /// A lease activated at <paramref name="now"/> that runs to the request's end.
    /// </summary>
    internal static AccessLease CreateLease(AccessRequest request, DateTime now)
    {
        var lease = new AccessLease
        {
            AccessRequestId = request.Id,
            OrganizationId = request.OrganizationId,
            CollectionId = request.CollectionId,
            CipherId = request.CipherId,
            RequesterId = request.RequesterId,
            NotBefore = now,
            NotAfter = request.NotAfter,
            CreationDate = now,
        };
        lease.SetNewId();
        return lease;
    }

    /// <summary>
    /// The condition kind an automatic approval records: the single automated kind, or null when there is none.
    /// </summary>
    internal static AccessConditionKind? AutomatedConditionKind(string? conditions)
    {
        var automatedKinds = ReadConditionKinds(conditions)
            .Where(k => k != _humanApprovalKind)
            .Distinct()
            .ToList();

        if (automatedKinds is not [var kind] || kind != _ipAllowlistKind)
        {
            return null;
        }

        return AccessConditionKind.IpAllowlist;
    }

    private static AccessDecision CreateDecision(Guid accessRequestId, AccessDeciderKind deciderKind,
        Guid? approverId, AccessConditionKind? conditionKind, AccessDecisionVerdict verdict, string? comment,
        DateTime now)
    {
        var decision = new AccessDecision
        {
            AccessRequestId = accessRequestId,
            DeciderKind = deciderKind,
            ApproverId = approverId,
            ConditionKind = conditionKind,
            Verdict = verdict,
            Comment = string.IsNullOrWhiteSpace(comment) ? null : comment,
            CreationDate = now,
        };
        decision.SetNewId();
        return decision;
    }

    private static List<string> ReadConditionKinds(string? conditions)
    {
        if (string.IsNullOrWhiteSpace(conditions))
        {
            return [];
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(conditions);
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("The access rule's conditions are not readable JSON.", ex);
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            return document.RootElement.EnumerateArray()
                .Where(c => c.ValueKind == JsonValueKind.Object)
                .Select(c => c.TryGetProperty("kind", out var kind) && kind.ValueKind == JsonValueKind.String
                    ? kind.GetString()
                    : null)
                .OfType<string>()
                .ToList();
        }
    }
}
