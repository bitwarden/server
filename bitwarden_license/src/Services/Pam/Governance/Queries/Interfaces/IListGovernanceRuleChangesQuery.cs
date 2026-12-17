using Bit.Services.Pam.Governance.Models;

namespace Bit.Services.Pam.Governance.Queries.Interfaces;

/// <param name="Truncated">The audit walk hit its cap, so older changes in the range are missing.</param>
public record GovernanceRuleChangesPage(GovernancePage<GovernanceRuleChange> Page, bool Truncated);

public interface IListGovernanceRuleChangesQuery
{
    /// <exception cref="Bit.Core.Exceptions.NotFoundException">The SQL audit kill switch is on, which withdraws the
    /// trail this is read from.</exception>
    Task<GovernanceRuleChangesPage> ListAsync(
        Guid organizationId, DateTime? start, DateTime? end, int offset, int pageSize);
}
