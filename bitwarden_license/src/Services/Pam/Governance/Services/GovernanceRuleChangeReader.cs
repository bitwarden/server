using Bit.Pam.Enums;
using Bit.Services.Pam.Governance.Models;

namespace Bit.Services.Pam.Governance.Services;

/// <inheritdoc cref="IGovernanceRuleChangeReader"/>
/// <remarks>
/// The acting user is dropped here, so nothing downstream can return it.
/// </remarks>
public class GovernanceRuleChangeReader : IGovernanceRuleChangeReader
{
    private static readonly AccessAuditEventKind[] _ruleChangeKinds =
        [AccessAuditEventKind.RuleCreated, AccessAuditEventKind.RuleUpdated, AccessAuditEventKind.RuleDeleted];

    private readonly IGovernanceAuditReader _auditReader;

    public GovernanceRuleChangeReader(IGovernanceAuditReader auditReader)
    {
        _auditReader = auditReader;
    }

    public async Task<GovernanceRuleChanges> ReadAsync(Guid organizationId, DateTime since, DateTime until)
    {
        var walk = await _auditReader.ReadAsync(organizationId, since, until, _ruleChangeKinds);

        // A rule's creation Attempt carries no rule id, so an event without one cannot be reported anyway.
        var changes = walk.Events
            .Where(e => e.Phase == AccessAuditEventPhase.Outcome && e.AccessRuleId is not null)
            .Select(e => new GovernanceRuleChange(e.AccessRuleId!.Value, e.Kind, e.OccurredDate))
            .OrderByDescending(c => c.OccurredDate)
            .ThenBy(c => c.RuleId)
            .ThenBy(c => c.Kind)
            .ToList();

        return new GovernanceRuleChanges(changes, walk.Truncated);
    }
}
