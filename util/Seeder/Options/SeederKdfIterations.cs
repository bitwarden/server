namespace Bit.Seeder.Options;

/// <summary>
/// PBKDF2 iteration counts for seeded accounts.
/// </summary>
public static class SeederKdfIterations
{
    /// <summary>
    /// The count that clients use for new accounts.
    /// </summary>
    public const int Default = 600_000;

    /// <summary>
    /// Below the minimum for new accounts, to seed faster and to seed older accounts, whose KDF settings clients upgrade.
    /// </summary>
    public const int Min = 5_000;
}
