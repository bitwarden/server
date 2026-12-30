using Bit.Seeder.Data.Generators;

namespace Bit.Seeder.Services;

/// <summary>
/// The process-wide pool of fake SSH keys that seeded SSH key ciphers draw from.
/// </summary>
public static class SshKeyPool
{
    /// <summary>
    /// Generates every key the pool does not hold yet, and returns the pool size. Blocks until the pool is full.
    /// </summary>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="cancellationToken"/> was canceled. Keys generated before that stay in the pool.
    /// </exception>
    public static int Fill(CancellationToken cancellationToken) => SshKeyDataGenerator.FillPool(cancellationToken);
}
