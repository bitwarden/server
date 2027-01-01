using Bit.Core.AdminConsole.Enums.Provider;
using Bit.Seeder.Models;

namespace Bit.Seeder.Options;

/// <summary>
/// Options for seeding a provider, its members (if its type has them) and its client organizations.
/// </summary>
public record ProviderOptions
{
    /// <summary>
    /// Seat minimum of each plan unless one is set.
    /// </summary>
    public const int DefaultSeatMinimum = 10;

    /// <summary>
    /// Display name of the provider.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Base email domain. The first admin's email is "admin@{Domain}" unless <see cref="AdminEmail"/> is set, and each
    /// client's domain is "client{n}.{Domain}".
    /// </summary>
    public required string Domain { get; init; }

    /// <summary>
    /// Determines the provider's plans and the plan of each client.
    /// </summary>
    public required ProviderType Type { get; init; }

    /// <summary>
    /// Seat minimum of the Teams (Monthly) plan. Used only for an MSP.
    /// </summary>
    public int TeamsSeatMinimum { get; init; } = DefaultSeatMinimum;

    /// <summary>
    /// Seat minimum of the Enterprise (Monthly) plan. Used for an MSP and a Business Unit.
    /// </summary>
    public int EnterpriseSeatMinimum { get; init; } = DefaultSeatMinimum;

    /// <summary>
    /// Number of client organizations to seed and link to the provider.
    /// </summary>
    public int Clients { get; init; }

    /// <summary>
    /// Number of Service Users to seed, as "service-user{n}@{Domain}". Not used for a Reseller.
    /// </summary>
    public int ServiceUsers { get; init; }

    /// <summary>
    /// Number of Provider Admins to seed besides the first one, as "admin{n}@{Domain}". Not used for a Reseller.
    /// </summary>
    public int ExtraAdmins { get; init; }

    /// <summary>
    /// Replaces the first admin's default email. Not used for a Reseller.
    /// </summary>
    public string? AdminEmail { get; init; }

    /// <summary>
    /// KDF iteration count for every provider member and client member.
    /// </summary>
    public int KdfIterations { get; init; } = UserSeed.DefaultKdfIterations;

    /// <summary>
    /// Password for every provider member and client member. Defaults to "asdfasdfasdf" if not specified.
    /// </summary>
    public string? Password { get; init; }
}
