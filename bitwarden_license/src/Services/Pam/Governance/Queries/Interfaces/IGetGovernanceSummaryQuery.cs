using Bit.Services.Pam.Governance.Models;

namespace Bit.Services.Pam.Governance.Queries.Interfaces;

/// <summary>
/// The Coverage page's summary: shared-collection and item coverage and the enabled rule count, recomputed from the
/// organization's current inventory on every call.
/// </summary>
public interface IGetGovernanceSummaryQuery
{
    Task<GovernanceCoverage> GetAsync(Guid organizationId);
}
