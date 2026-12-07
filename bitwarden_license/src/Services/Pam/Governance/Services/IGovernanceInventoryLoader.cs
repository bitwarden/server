using Bit.Services.Pam.Governance.Models;

namespace Bit.Services.Pam.Governance.Services;

/// <summary>Reads an organization's <see cref="GovernanceInventory"/> with set-based repository reads.</summary>
public interface IGovernanceInventoryLoader
{
    Task<GovernanceInventory> LoadAsync(Guid organizationId);
}
