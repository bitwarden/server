using Microsoft.Extensions.Configuration;

namespace Bit.Core.Billing.Settings;

/// <summary>
/// Deploy-time billing capabilities, bound from the <c>globalSettings:billing</c> configuration section.
/// </summary>
public sealed class BillingCapabilitySettings
{
    /// <summary>The configuration section these settings are read from.</summary>
    public const string SectionName = "globalSettings:billing";

    /// <summary>
    /// Whether this deployment has a payment processor. Defaults to <see langword="true"/>. Deployments with no
    /// payment processor, such as FedRAMP, set <c>globalSettings__billing__hasPaymentProcessor=false</c>.
    /// </summary>
    public bool HasPaymentProcessor { get; set; } = true;

    /// <summary>
    /// Reads the settings directly from <paramref name="configuration"/>, for startup code that runs before
    /// services are available. Request-time code injects <c>IOptions&lt;BillingCapabilitySettings&gt;</c> instead.
    /// </summary>
    /// <exception cref="InvalidOperationException">A value in the section cannot be converted to its property type.</exception>
    public static BillingCapabilitySettings FromConfiguration(IConfiguration configuration) =>
        configuration.GetSection(SectionName).Get<BillingCapabilitySettings>() ?? new BillingCapabilitySettings();
}
