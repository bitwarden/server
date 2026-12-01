using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Bit.Core.Billing.Settings;

/// <summary>
/// Logs the deployment's <see cref="BillingCapabilitySettings"/> once when the host starts.
/// </summary>
public sealed class BillingCapabilityStartupLogger(
    IOptions<BillingCapabilitySettings> settings,
    ILogger<BillingCapabilityStartupLogger> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation(Core.Constants.BypassFiltersEventId,
            "Billing capability: HasPaymentProcessor={HasPaymentProcessor}", settings.Value.HasPaymentProcessor);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
