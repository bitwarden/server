using Bit.Core.Exceptions;
using Bit.Services.Pam.Governance.Models;
using Bit.Services.Pam.Governance.Queries.Interfaces;
using Bit.Services.Pam.Governance.Services;

namespace Bit.Services.Pam.Governance.Queries;

/// <inheritdoc cref="IListGovernanceRuleChangesQuery"/>
public class ListGovernanceRuleChangesQuery : IListGovernanceRuleChangesQuery
{
    private readonly IGovernanceRuleChangeReader _ruleChangeReader;
    private readonly IGovernanceAuditReader _auditReader;
    private readonly TimeProvider _timeProvider;

    public ListGovernanceRuleChangesQuery(
        IGovernanceRuleChangeReader ruleChangeReader,
        IGovernanceAuditReader auditReader,
        TimeProvider timeProvider)
    {
        _ruleChangeReader = ruleChangeReader;
        _auditReader = auditReader;
        _timeProvider = timeProvider;
    }

    public async Task<GovernanceRuleChangesPage> ListAsync(
        Guid organizationId, DateTime? start, DateTime? end, int offset, int pageSize)
    {
        // The trail is incomplete while the kill switch is on, so what is read from it is withdrawn with it.
        if (!_auditReader.IsAvailable)
        {
            throw new NotFoundException();
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var (windowStart, windowEnd) = GovernanceWindow.Resolve(start, end, now);

        var changes = await _ruleChangeReader.ReadAsync(organizationId, windowStart, windowEnd);

        return new GovernanceRuleChangesPage(
            GovernancePage<GovernanceRuleChange>.Slice(changes.All, offset, pageSize),
            changes.Truncated);
    }
}
