namespace Bit.Seeder.Models;

/// <summary>
/// Result of seeding a provider, with the logins of its members and its client organizations, and their
/// decrypted keys. A Reseller has no members.
/// </summary>
public record ProviderSeedResult(
    Guid ProviderId,
    IReadOnlyList<ProviderMemberSeedResult> Members,
    string Password,
    IReadOnlyList<ProviderClientSeedResult> Clients,
    SeedCredentials Credentials);
