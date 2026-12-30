using System.Globalization;
using Bit.Core.Billing.Pricing.NoPaymentProcessor;
using Bit.Core.Billing.Settings;
using Bit.Core.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Bit.Core.Billing.Pricing;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the <see cref="IPricingClient"/>. When <paramref name="capability"/> has no payment processor
    /// (<see cref="BillingCapabilitySettings.HasPaymentProcessor"/> is <see langword="false"/>), registers
    /// <see cref="StaticPricingClient"/>, which serves the compiled-in FedRAMP plan catalog; otherwise registers
    /// <see cref="PricingClient"/>, which calls the Pricing Service.
    /// </summary>
    public static void AddPricingClient(this IServiceCollection services, BillingCapabilitySettings capability)
    {
        if (!capability.HasPaymentProcessor)
        {
            services.TryAddSingleton<IPricingClient, StaticPricingClient>();
            return;
        }

        services.AddHttpClient<IPricingClient, PricingClient>((serviceProvider, httpClient) =>
        {
            var globalSettings = serviceProvider.GetRequiredService<GlobalSettings>();
            if (string.IsNullOrEmpty(globalSettings.PricingUri))
            {
                return;
            }
            httpClient.BaseAddress = new Uri(globalSettings.PricingUri);
            httpClient.DefaultRequestHeaders.Add("Accept", "application/json");
            httpClient.DefaultRequestHeaders.Add(
                "Bitwarden-Region",
                globalSettings.BaseServiceUri.CloudRegion?.ToLower(CultureInfo.InvariantCulture) ?? "us"
            );
            if (!string.IsNullOrEmpty(globalSettings.PricingApiKey))
            {
                httpClient.DefaultRequestHeaders.Add("X-Pricing-Api-Key", globalSettings.PricingApiKey);
            }
        });
    }
}
