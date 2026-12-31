namespace Bit.Seeder.Models;

/// <summary>
/// Result of seeding a provider, with the logins of its members and its client organizations. A Reseller has no members.
/// </summary>
public record ProviderSeedResult(
    Guid ProviderId,
    IReadOnlyList<ProviderMemberSeedResult> Members,
    string Password,
    IReadOnlyList<ProviderClientSeedResult> Clients);
