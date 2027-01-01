using Bit.Core.AdminConsole.Enums.Provider;

namespace Bit.Seeder.Options;

/// <summary>
/// Options for seeding a provider, its admin (if its type has one) and its client organizations.
/// </summary>
public record ProviderOptions
{
    /// <summary>
    /// Display name of the provider.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Base email domain. The admin's email is "admin@{Domain}", and each client's domain is "client{n}.{Domain}".
    /// </summary>
    public required string Domain { get; init; }

    /// <summary>
    /// Determines the provider's plans and the plan of each client.
    /// </summary>
    public required ProviderType Type { get; init; }

    /// <summary>
    /// Seat minimum of the Teams (Monthly) plan. Used only for an MSP.
    /// </summary>
    public required int TeamsSeatMinimum { get; init; }

    /// <summary>
    /// Seat minimum of the Enterprise (Monthly) plan. Used for an MSP and a Business Unit.
    /// </summary>
    public required int EnterpriseSeatMinimum { get; init; }

    /// <summary>
    /// Number of client organizations to seed and link to the provider.
    /// </summary>
    public int Clients { get; init; }

    /// <summary>
    /// Password for the admin and every client member. Defaults to "asdfasdfasdf" if not specified.
    /// </summary>
    public string? Password { get; init; }
}
