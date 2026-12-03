using Bit.Core.Billing.Pricing;
using Bit.Core.Billing.Pricing.NoPaymentProcessor;
using Bit.Core.Billing.Settings;
using Bit.Core.Settings;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Bit.Core.Test.Billing.Pricing;

public class ServiceCollectionExtensionsTests
{
    private const string PricingApiKeyHeader = "X-Pricing-Api-Key";

    // Obviously-synthetic test value; the server does not enforce the pricing
    // service's >=32 character rule, so any non-empty value exercises the guard.
    private const string ApiKey = "test-pricing-api-key-0123456789abcdef";

    [Fact]
    public void AddPricingClient_WhenApiKeyConfigured_SendsApiKeyHeader()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddSingleton(new GlobalSettings
        {
            PricingUri = "https://test.com/",
            PricingApiKey = ApiKey
        });
        services.AddLogging();
        services.AddPricingClient(new BillingCapabilitySettings());

        using var provider = services.BuildServiceProvider();

        // Act
        var httpClient = provider
            .GetRequiredService<IHttpClientFactory>()
            .CreateClient(nameof(IPricingClient));

        // Assert
        Assert.True(httpClient.DefaultRequestHeaders.Contains(PricingApiKeyHeader));
        Assert.Equal(ApiKey, httpClient.DefaultRequestHeaders.GetValues(PricingApiKeyHeader).Single());
    }

    [Fact]
    public void AddPricingClient_WhenApiKeyNotConfigured_DoesNotSendApiKeyHeader()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddSingleton(new GlobalSettings { PricingUri = "https://test.com/" });
        services.AddLogging();
        services.AddPricingClient(new BillingCapabilitySettings());

        using var provider = services.BuildServiceProvider();

        // Act
        var httpClient = provider
            .GetRequiredService<IHttpClientFactory>()
            .CreateClient(nameof(IPricingClient));

        // Assert
        Assert.False(httpClient.DefaultRequestHeaders.Contains(PricingApiKeyHeader));
    }

    [Fact]
    public void AddPricingClient_NoPaymentProcessor_ResolvesStaticPricingClient()
    {
        using var provider = BuildProvider(new BillingCapabilitySettings { HasPaymentProcessor = false });

        Assert.IsType<StaticPricingClient>(provider.GetRequiredService<IPricingClient>());
    }

    [Fact]
    public void AddPricingClient_HasPaymentProcessor_ResolvesHttpPricingClient()
    {
        using var provider = BuildProvider(new BillingCapabilitySettings { HasPaymentProcessor = true });

        Assert.IsType<PricingClient>(provider.GetRequiredService<IPricingClient>());
    }

    [Fact]
    public void AddPricingClient_DefaultCapability_ResolvesHttpPricingClient()
    {
        using var provider = BuildProvider(new BillingCapabilitySettings());

        Assert.IsType<PricingClient>(provider.GetRequiredService<IPricingClient>());
    }

    private static ServiceProvider BuildProvider(BillingCapabilitySettings capability)
    {
        var services = new ServiceCollection();
        services.AddSingleton(new GlobalSettings { PricingUri = "https://test.com/" });
        services.AddLogging();
        services.AddPricingClient(capability);
        return services.BuildServiceProvider();
    }
}
