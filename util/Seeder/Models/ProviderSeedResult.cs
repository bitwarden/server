namespace Bit.Seeder.Models;

/// <summary>
/// Result of seeding a provider, with the login of its admin and its client organizations. The admin email is null for
/// a Reseller, which has no admin.
/// </summary>
public record ProviderSeedResult(
    Guid ProviderId,
    string? AdminEmail,
    string Password,
    IReadOnlyList<ProviderClientSeedResult> Clients);
