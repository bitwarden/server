using Bit.Core.KeyManagement.Kdf;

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

    /// <summary>
    /// The maximum that the server accepts for an account.
    /// </summary>
    public static int Max => KdfConstants.PBKDF2_ITERATIONS.Max;

    /// <summary>
    /// Throws when the count is set and outside <see cref="Min"/> to <see cref="Max"/>.
    /// </summary>
    public static void EnsureInRange(int? iterations, string parameterName)
    {
        if (iterations < Min || iterations > Max)
        {
            throw new ArgumentOutOfRangeException(parameterName, iterations,
                $"{parameterName} must be between {Min:N0} and {Max:N0}.");
        }
    }
}
