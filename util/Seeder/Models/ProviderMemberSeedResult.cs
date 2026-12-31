using Bit.Core.AdminConsole.Enums.Provider;

namespace Bit.Seeder.Models;

/// <summary>
/// The login and role of a member seeded into a provider.
/// </summary>
public record ProviderMemberSeedResult(string Email, ProviderUserType Type);
