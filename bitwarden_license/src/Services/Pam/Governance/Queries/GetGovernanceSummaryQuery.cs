using Bit.Services.Pam.Governance.Logic;
using Bit.Services.Pam.Governance.Models;
using Bit.Services.Pam.Governance.Queries.Interfaces;
using Bit.Services.Pam.Governance.Services;

namespace Bit.Services.Pam.Governance.Queries;

/// <inheritdoc cref="IGetGovernanceSummaryQuery"/>
public class GetGovernanceSummaryQuery(IGovernanceInventoryLoader inventoryLoader) : IGetGovernanceSummaryQuery
{
    public async Task<GovernanceCoverage> GetAsync(Guid organizationId) =>
        GovernanceCoverageCalculator.Calculate(await inventoryLoader.LoadAsync(organizationId));
}
