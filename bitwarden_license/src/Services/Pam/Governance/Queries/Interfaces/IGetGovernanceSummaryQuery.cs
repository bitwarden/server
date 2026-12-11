using Bit.Services.Pam.Governance.Models;

namespace Bit.Services.Pam.Governance.Queries.Interfaces;

/// <summary>The organization-wide aggregates of the governance dashboard, in one read.</summary>
public interface IGetGovernanceSummaryQuery
{
    /// <param name="start">Inclusive start of the window the sensitivity and rule-change figures cover. Null reaches
    /// <see cref="GovernanceWindow.DefaultLookbackDays"/> back from the end.</param>
    /// <param name="end">Inclusive end of that window. Null is now.</param>
    /// <exception cref="Bit.Core.Exceptions.BadRequestException">The window is wider than the retention window.</exception>
    Task<GovernanceSummary> GetAsync(Guid organizationId, DateTime? start, DateTime? end);
}
