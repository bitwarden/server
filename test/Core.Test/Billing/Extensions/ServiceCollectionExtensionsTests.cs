using Bit.Core.Billing.Extensions;
using Bit.Core.Billing.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Xunit;

namespace Bit.Core.Test.Billing.Extensions;

public class ServiceCollectionExtensionsTests
{
    private const string HasPaymentProcessorKey = "globalSettings:billing:hasPaymentProcessor";

    [Fact]
    public void AddBillingOperations_KeyAbsent_OptionsHasPaymentProcessorTrue()
    {
        using var provider = Build(new Dictionary<string, string?>()).BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<BillingCapabilitySettings>>();

        Assert.True(options.Value.HasPaymentProcessor);
    }

    [Fact]
    public void AddBillingOperations_KeyFalse_OptionsHasPaymentProcessorFalse()
    {
        using var provider = Build(new Dictionary<string, string?> { { HasPaymentProcessorKey, "false" } })
            .BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<BillingCapabilitySettings>>();

        Assert.False(options.Value.HasPaymentProcessor);
    }

    [Fact]
    public void AddBillingOperations_KeyFalse_MonitorAndSnapshotMatch()
    {
        using var provider = Build(new Dictionary<string, string?> { { HasPaymentProcessorKey, "false" } })
            .BuildServiceProvider();
        using var scope = provider.CreateScope();

        var monitor = provider.GetRequiredService<IOptionsMonitor<BillingCapabilitySettings>>();
        var snapshot = scope.ServiceProvider.GetRequiredService<IOptionsSnapshot<BillingCapabilitySettings>>();

        Assert.False(monitor.CurrentValue.HasPaymentProcessor);
        Assert.False(snapshot.Value.HasPaymentProcessor);
    }

    [Fact]
    public void AddBillingOperations_CalledTwice_RegistersStartupLoggerOnce()
    {
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();

        services.AddBillingOperations(configuration);
        services.AddBillingOperations(configuration);

        Assert.Single(services, descriptor =>
            descriptor.ServiceType == typeof(IHostedService) &&
            descriptor.ImplementationType == typeof(BillingCapabilityStartupLogger));
    }

    private static ServiceCollection Build(Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        services.AddBillingOperations(configuration);
        return services;
    }
}
