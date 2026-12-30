namespace Bit.Seeder.Options;

/// <summary>
/// Options for seeding a Managed Service Provider and its admin.
/// </summary>
public record ProviderOptions
{
    /// <summary>
    /// Display name of the provider.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Email domain of the admin, whose email is "admin@{Domain}".
    /// </summary>
    public required string Domain { get; init; }

    /// <summary>
    /// Seat minimum of the Teams (Monthly) plan.
    /// </summary>
    public required int TeamsSeatMinimum { get; init; }

    /// <summary>
    /// Seat minimum of the Enterprise (Monthly) plan.
    /// </summary>
    public required int EnterpriseSeatMinimum { get; init; }

    /// <summary>
    /// Password for the admin. Defaults to "asdfasdfasdf" if not specified.
    /// </summary>
    public string? Password { get; init; }
}
