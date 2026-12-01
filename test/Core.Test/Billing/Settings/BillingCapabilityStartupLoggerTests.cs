using Bit.Core.Billing.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Xunit;

namespace Bit.Core.Test.Billing.Settings;

public class BillingCapabilityStartupLoggerTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StartAsync_LogsCapabilityStateOnce(bool hasPaymentProcessor)
    {
        var logger = new FakeLogger<BillingCapabilityStartupLogger>();
        var sut = new BillingCapabilityStartupLogger(
            Options.Create(new BillingCapabilitySettings { HasPaymentProcessor = hasPaymentProcessor }),
            logger);

        await sut.StartAsync(CancellationToken.None);

        var record = Assert.Single(logger.Collector.GetSnapshot());
        Assert.Equal(LogLevel.Information, record.Level);
        Assert.Equal(Constants.BypassFiltersEventId, record.Id.Id);
        Assert.Contains(record.StructuredState!,
            kv => kv.Key == "HasPaymentProcessor" && kv.Value == hasPaymentProcessor.ToString());
    }

    [Fact]
    public async Task StopAsync_LogsNothing()
    {
        var logger = new FakeLogger<BillingCapabilityStartupLogger>();
        var sut = new BillingCapabilityStartupLogger(Options.Create(new BillingCapabilitySettings()), logger);

        await sut.StopAsync(CancellationToken.None);

        Assert.Empty(logger.Collector.GetSnapshot());
    }
}
