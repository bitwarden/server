using Bit.Services.Pam.Governance.Models;

namespace Bit.Services.Pam.Governance.Services;

/// <summary>Loads an organization's <see cref="GovernanceInventory"/> in a fixed number of set-based reads.</summary>
public interface IGovernanceInventoryLoader
{
    Task<GovernanceInventory> LoadAsync(Guid organizationId);
}
