namespace Bit.Seeder.Models;

/// <summary>
/// Result of seeding a provider, with the login of its admin.
/// </summary>
public record ProviderSeedResult(Guid ProviderId, string AdminEmail, string Password);
