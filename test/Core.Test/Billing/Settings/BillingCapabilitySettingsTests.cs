using Bit.Core.Billing.Settings;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Bit.Core.Test.Billing.Settings;

public class BillingCapabilitySettingsTests
{
    private const string HasPaymentProcessorKey = "globalSettings:billing:hasPaymentProcessor";

    [Fact]
    public void FromConfiguration_KeyAbsent_ReturnsTrue()
    {
        var configuration = Build(new Dictionary<string, string?>());

        var result = BillingCapabilitySettings.FromConfiguration(configuration);

        Assert.True(result.HasPaymentProcessor);
    }

    [Fact]
    public void FromConfiguration_KeyFalse_ReturnsFalse()
    {
        var configuration = Build(new Dictionary<string, string?> { { HasPaymentProcessorKey, "false" } });

        var result = BillingCapabilitySettings.FromConfiguration(configuration);

        Assert.False(result.HasPaymentProcessor);
    }

    [Fact]
    public void FromConfiguration_KeyTrue_ReturnsTrue()
    {
        var configuration = Build(new Dictionary<string, string?> { { HasPaymentProcessorKey, "true" } });

        var result = BillingCapabilitySettings.FromConfiguration(configuration);

        Assert.True(result.HasPaymentProcessor);
    }

    [Theory]
    [InlineData("False")]
    [InlineData("FALSE")]
    public void FromConfiguration_KeyFalseAnyCase_ReturnsFalse(string value)
    {
        var configuration = Build(new Dictionary<string, string?> { { HasPaymentProcessorKey, value } });

        var result = BillingCapabilitySettings.FromConfiguration(configuration);

        Assert.False(result.HasPaymentProcessor);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("no")]
    public void FromConfiguration_KeyInvalid_Throws(string value)
    {
        var configuration = Build(new Dictionary<string, string?> { { HasPaymentProcessorKey, value } });

        Assert.Throws<InvalidOperationException>(() => BillingCapabilitySettings.FromConfiguration(configuration));
    }

    [Fact]
    public void FromConfiguration_KeyExplicitNull_ReturnsFalse()
    {
        var configuration = Build(new Dictionary<string, string?> { { HasPaymentProcessorKey, null } });

        var result = BillingCapabilitySettings.FromConfiguration(configuration);

        Assert.False(result.HasPaymentProcessor);
    }

    private static IConfiguration Build(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();
}
