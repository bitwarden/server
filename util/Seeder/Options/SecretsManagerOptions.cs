namespace Bit.Seeder.Options;

/// <summary>
/// Secrets Manager seats and machine account limit for a seeded organization.
/// </summary>
public sealed record SecretsManagerOptions
{
    /// <summary>
    /// Secrets Manager seats. Null means the plan's base.
    /// </summary>
    public int? Seats { get; init; }

    /// <summary>
    /// Machine account limit. Null means the plan's base.
    /// </summary>
    public int? MachineAccountLimit { get; init; }
}
