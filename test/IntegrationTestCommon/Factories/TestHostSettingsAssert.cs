using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

#nullable enable

namespace Bit.IntegrationTestCommon.Factories;

/// <summary>
/// Asserts that a test host has the settings that <see cref="WebApplicationFactoryBase{T}"/> applies to every test host.
/// </summary>
public static class TestHostSettingsAssert
{
    public static void HasTestHostSettings<T>(WebApplicationFactoryBase<T> factory)
        where T : class
    {
        var configuration = (IConfigurationRoot)factory.Services.GetRequiredService<IConfiguration>();

        Assert.Equal("true", configuration["OTEL_SDK_DISABLED"]);
        Assert.Equal("false", configuration["OpenTelemetry:Enabled"]);
        Assert.DoesNotContain(configuration.Providers.OfType<FileConfigurationProvider>(), p => p.Source.ReloadOnChange);
    }
}
