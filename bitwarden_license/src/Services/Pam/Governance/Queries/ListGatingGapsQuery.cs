using Bit.Services.Pam.Governance.Logic;
using Bit.Services.Pam.Governance.Models;
using Bit.Services.Pam.Governance.Queries.Interfaces;
using Bit.Services.Pam.Governance.Services;

namespace Bit.Services.Pam.Governance.Queries;

/// <inheritdoc cref="IListGatingGapsQuery"/>
public class ListGatingGapsQuery(IGovernanceInventoryLoader inventoryLoader) : IListGatingGapsQuery
{
    public async Task<IReadOnlyList<GatingGap>> ListAsync(Guid organizationId) =>
        GatingGapFinder.Find(await inventoryLoader.LoadAsync(organizationId));
}
