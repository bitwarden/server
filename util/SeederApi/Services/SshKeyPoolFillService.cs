using System.Diagnostics;
using Bit.Seeder.Services;

namespace Bit.SeederApi.Services;

/// <summary>
/// Fills the <see cref="SshKeyPool"/> once, in the background, when the host starts.
/// </summary>
public sealed class SshKeyPoolFillService(ILogger<SshKeyPoolFillService> logger) : BackgroundService
{
    /// <inheritdoc />
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Blocking here does not delay startup: from .NET 10, BackgroundService runs all of ExecuteAsync on a pool thread.
        var stopwatch = Stopwatch.StartNew();
        var keyCount = SshKeyPool.Fill(stoppingToken);

        logger.LogInformation(
            "Filled the SSH key pool with {KeyCount} keys in {ElapsedMilliseconds} ms",
            keyCount,
            stopwatch.ElapsedMilliseconds);

        return Task.CompletedTask;
    }
}
