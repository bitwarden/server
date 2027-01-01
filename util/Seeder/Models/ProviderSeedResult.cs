namespace Bit.Seeder.Models;

/// <summary>
/// Result of seeding a provider, with the login of its admin and its client organizations.
/// </summary>
public record ProviderSeedResult(
    Guid ProviderId,
    string AdminEmail,
    string Password,
    IReadOnlyList<ProviderClientSeedResult> Clients);
