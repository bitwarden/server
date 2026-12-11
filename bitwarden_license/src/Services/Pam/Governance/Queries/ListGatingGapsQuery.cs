using Bit.Services.Pam.Governance.Logic;
using Bit.Services.Pam.Governance.Models;
using Bit.Services.Pam.Governance.Queries.Interfaces;
using Bit.Services.Pam.Governance.Services;

namespace Bit.Services.Pam.Governance.Queries;

/// <inheritdoc cref="IListGatingGapsQuery"/>
public class ListGatingGapsQuery : IListGatingGapsQuery
{
    private readonly IGovernanceInventoryLoader _inventoryLoader;

    public ListGatingGapsQuery(IGovernanceInventoryLoader inventoryLoader)
    {
        _inventoryLoader = inventoryLoader;
    }

    public async Task<GovernancePage<GatingGap>> ListAsync(Guid organizationId, int offset, int pageSize)
    {
        var inventory = await _inventoryLoader.LoadAsync(organizationId);
        return GovernancePage<GatingGap>.Slice(GatingGapFinder.Find(inventory), offset, pageSize);
    }
}
