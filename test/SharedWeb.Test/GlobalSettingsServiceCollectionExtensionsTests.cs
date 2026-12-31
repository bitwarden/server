using Bit.Core.Settings;
using Bit.SharedWeb.Utilities;
using Bitwarden.Server.Sdk.Environment.Setup;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Bit.SharedWeb.Test.Utilities;

public class GlobalSettingsServiceCollectionExtensionsTests
{
    [Fact]
    public void AddGlobalSettings_RegistersGlobalSettingsAndIGlobalSettingsAsSameSingleton()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(BuildConfiguration());
        services.AddSingleton(BuildEnvironment("Production"));

        services.AddGlobalSettings();

        using var provider = services.BuildServiceProvider();
        var concrete = provider.GetRequiredService<GlobalSettings>();
        var iface = provider.GetRequiredService<IGlobalSettings>();

        Assert.Same(concrete, iface);
    }

    [Fact]
    public void AddGlobalSettings_BindsGlobalSettingsConfigurationSection()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(BuildConfiguration(new()
        {
            { "GlobalSettings:SiteName", "bound-site" },
        }));
        services.AddSingleton(BuildEnvironment("Production"));

        services.AddGlobalSettings();

        using var provider = services.BuildServiceProvider();
        Assert.Equal("bound-site", provider.GetRequiredService<GlobalSettings>().SiteName);
    }

    [Fact]
    public void AddGlobalSettings_DoesNotOverrideExistingRegistration()
    {
        var preExisting = new GlobalSettings { SiteName = "pre-existing" };
        var services = new ServiceCollection();
        services.AddSingleton(preExisting);
        services.AddSingleton<IConfiguration>(BuildConfiguration(new()
        {
            { "GlobalSettings:SiteName", "should-not-bind" },
        }));
        services.AddSingleton(BuildEnvironment("Production"));

        services.AddGlobalSettings();

        using var provider = services.BuildServiceProvider();
        Assert.Same(preExisting, provider.GetRequiredService<GlobalSettings>());
        Assert.Equal("pre-existing", provider.GetRequiredService<GlobalSettings>().SiteName);
    }

    [Fact]
    public void AddGlobalSettings_DevelopmentWithDevelopSelfHosted_AppliesSelfHostOverride()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(BuildConfiguration(new()
        {
            { "GlobalSettings:SiteName", "base" },
            { "GlobalSettings:ProjectName", "base-project" },
            { "developSelfHosted", "true" },
            { "Dev:SelfHostOverride:GlobalSettings:SiteName", "override" },
        }));
        services.AddSingleton(BuildEnvironment("Development"));

        services.AddGlobalSettings();

        using var provider = services.BuildServiceProvider();
        var settings = provider.GetRequiredService<GlobalSettings>();
        Assert.Equal("override", settings.SiteName);
        Assert.Equal("base-project", settings.ProjectName);
    }

    [Fact]
    public void AddGlobalSettings_NotDevelopment_IgnoresSelfHostOverride()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(BuildConfiguration(new()
        {
            { "GlobalSettings:SiteName", "base" },
            { "developSelfHosted", "true" },
            { "Dev:SelfHostOverride:GlobalSettings:SiteName", "override" },
        }));
        services.AddSingleton(BuildEnvironment("Production"));

        services.AddGlobalSettings();

        using var provider = services.BuildServiceProvider();
        Assert.Equal("base", provider.GetRequiredService<GlobalSettings>().SiteName);
    }

    [Fact]
    public void AddGlobalSettings_DevelopmentWithoutDevelopSelfHostedFlag_IgnoresSelfHostOverride()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(BuildConfiguration(new()
        {
            { "GlobalSettings:SiteName", "base" },
            { "Dev:SelfHostOverride:GlobalSettings:SiteName", "override" },
        }));
        services.AddSingleton(BuildEnvironment("Development"));

        services.AddGlobalSettings();

        using var provider = services.BuildServiceProvider();
        Assert.Equal("base", provider.GetRequiredService<GlobalSettings>().SiteName);
    }

    [Fact]
    public void AddGlobalSettingsServices_NonIndexedAllowedAlgorithms_Throws()
    {
        var services = new ServiceCollection();
        var configuration = BuildConfiguration(new()
        {
            { "GlobalSettings:fido2:allowedAlgorithms", "ES256,RS256" },
        });

        var exception = Assert.Throws<InvalidOperationException>(
            () => services.AddGlobalSettingsServices(configuration, BuildEnvironment("Production")));

        Assert.Contains("GlobalSettings:fido2:allowedAlgorithms is malformed: the values are not indexed", exception.Message);
    }

    [Fact]
    public void AddGlobalSettingsServices_AllowedAlgorithmsNotSet_LeavesTheListNull()
    {
        var services = new ServiceCollection();

        var settings = services.AddGlobalSettingsServices(BuildConfiguration(), BuildEnvironment("Production"));

        Assert.Null(settings.Fido2.AllowedAlgorithms);
    }

    [Theory]
    [InlineData("ES256")]
    [InlineData("ES256", "RS256")]
    [InlineData("ES512", "PS256", "RS256")]
    public void AddGlobalSettingsServices_IndexedAllowedAlgorithms_BindsTheList(params string[] algorithms)
    {
        var services = new ServiceCollection();
        var configuration = BuildConfiguration(algorithms
            .Select((algorithm, index) => (algorithm, index))
            .ToDictionary(e => $"GlobalSettings:fido2:allowedAlgorithms:{e.index}", e => (string?)e.algorithm));

        var settings = services.AddGlobalSettingsServices(configuration, BuildEnvironment("Production"));

        Assert.Equal(algorithms, settings.Fido2.AllowedAlgorithms);
    }

    [Fact]
    public void AddGlobalSettings_SelfHostOverrideWithNonIndexedAllowedAlgorithms_Throws()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(BuildConfiguration(new()
        {
            { "developSelfHosted", "true" },
            { "Dev:SelfHostOverride:GlobalSettings:fido2:allowedAlgorithms", "ES256,RS256" },
        }));
        services.AddSingleton(BuildEnvironment("Development"));

        services.AddGlobalSettings();

        using var provider = services.BuildServiceProvider();
        var exception = Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<GlobalSettings>());
        Assert.Contains("Dev:SelfHostOverride:GlobalSettings:fido2:allowedAlgorithms is malformed: the values are not indexed", exception.Message);
    }

    [Fact]
    public void AddGlobalSettingsServices_BindsConfigurationAndExposesAsSingletonInstance()
    {
        var services = new ServiceCollection();
        var configuration = BuildConfiguration(new()
        {
            { "GlobalSettings:SiteName", "bound-site" },
        });
        var environment = BuildEnvironment("Production");

        var returned = services.AddGlobalSettingsServices(configuration, environment);

        Assert.Equal("bound-site", returned.SiteName);

        using var provider = services.BuildServiceProvider();
        Assert.Same(returned, provider.GetRequiredService<GlobalSettings>());
        Assert.Same(returned, provider.GetRequiredService<IGlobalSettings>());
    }

    [Fact]
    public void AddGlobalSettingsServices_WhenAlreadyRegisteredAsInstance_ReturnsExistingWithoutReBinding()
    {
        var preExisting = new GlobalSettings { SiteName = "pre-existing" };
        var services = new ServiceCollection();
        services.AddSingleton(preExisting);
        services.AddSingleton<IGlobalSettings>(preExisting);

        var returned = services.AddGlobalSettingsServices(
            BuildConfiguration(new() { { "GlobalSettings:SiteName", "should-not-bind" } }),
            BuildEnvironment("Production"));

        Assert.Same(preExisting, returned);
        Assert.Equal("pre-existing", returned.SiteName);
    }

    [Fact]
    public void AddGlobalSettingsServices_WhenAlreadyRegisteredAsFactory_RemovesAndRebindsAsInstance()
    {
        var services = new ServiceCollection();
        services.AddSingleton(_ => new GlobalSettings { SiteName = "from-factory" });

        var returned = services.AddGlobalSettingsServices(
            BuildConfiguration(new() { { "GlobalSettings:SiteName", "bound-site" } }),
            BuildEnvironment("Production"));

        Assert.Equal("bound-site", returned.SiteName);

        using var provider = services.BuildServiceProvider();
        Assert.Same(returned, provider.GetRequiredService<GlobalSettings>());
    }

    [Fact]
    public void AddGlobalSettingsServices_DevelopmentWithDevelopSelfHosted_AppliesSelfHostOverride()
    {
        var services = new ServiceCollection();

        var returned = services.AddGlobalSettingsServices(
            BuildConfiguration(new()
            {
                { "GlobalSettings:SiteName", "base" },
                { "developSelfHosted", "true" },
                { "Dev:SelfHostOverride:GlobalSettings:SiteName", "override" },
            }),
            BuildEnvironment("Development"));

        Assert.Equal("override", returned.SiteName);
    }

    [Fact]
    public void AddGlobalSettings_WithDevSelfHostOverrideProvider_GetsOverrideFromConfiguration()
    {
        using var host = BuildHostWithDevSelfHostOverride(sourceAddedAfterward: null);

        Assert.Equal("override", host.Services.GetRequiredService<GlobalSettings>().SiteName);
    }

    [Fact]
    public void AddGlobalSettings_WithDevSelfHostOverrideProvider_DoesNotReapplyOverride()
    {
        // The override would beat this later source if AddGlobalSettings failed to detect the provider and
        // bound Dev:SelfHostOverride:GlobalSettings again.
        using var host = BuildHostWithDevSelfHostOverride(sourceAddedAfterward: new()
        {
            { "GlobalSettings:SiteName", "added-afterward" },
        });

        Assert.Equal("added-afterward", host.Services.GetRequiredService<GlobalSettings>().SiteName);
    }

    [Fact]
    public void AddGlobalSettingsServices_WithDevSelfHostOverrideProvider_DoesNotReapplyOverride()
    {
        using var host = BuildHostWithDevSelfHostOverride(sourceAddedAfterward: new()
        {
            { "GlobalSettings:SiteName", "added-afterward" },
        });

        var returned = new ServiceCollection().AddGlobalSettingsServices(
            host.Services.GetRequiredService<IConfiguration>(),
            host.Services.GetRequiredService<IHostEnvironment>());

        Assert.Equal("added-afterward", returned.SiteName);
    }

    [Theory]
    [InlineData(false, false, null)]
    [InlineData(true, false, "unknown")]
    [InlineData(true, true, "lite")]
    public void AddGlobalSettings_ConfiguresSelfHostDetailsFromGlobalSettings(
        bool selfHosted, bool liteDeployment, string? expectedFlavor)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(BuildConfiguration(new()
        {
            { "GlobalSettings:SelfHosted", selfHosted.ToString() },
            { "GlobalSettings:LiteDeployment", liteDeployment.ToString() },
        }));
        services.AddSingleton(BuildEnvironment("Production"));

        services.AddGlobalSettings();

        using var provider = services.BuildServiceProvider();
        var details = provider.GetRequiredService<IOptions<SelfHostDetails>>().Value;
        Assert.Equal(selfHosted, details.SelfHosted);
        Assert.Equal(expectedFlavor, details.SelfHostFlavor);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AddGlobalSettingsServices_ConfiguresSelfHostDetailsFromGlobalSettings(bool selfHosted)
    {
        var services = new ServiceCollection();

        services.AddGlobalSettingsServices(
            BuildConfiguration(new() { { "GlobalSettings:SelfHosted", selfHosted.ToString() } }),
            BuildEnvironment("Production"));

        using var provider = services.BuildServiceProvider();
        Assert.Equal(selfHosted, provider.GetRequiredService<IOptions<SelfHostDetails>>().Value.SelfHosted);
    }

    [Fact]
    public void AddGlobalSettingsServices_DevelopmentWithDevelopSelfHosted_ReportsSelfHostedFromOverride()
    {
        // Without ConfigureDevSelfHostOverride(), only the bound GlobalSettings sees the override.
        // Configuration still says globalSettings:selfHosted is false.
        var services = new ServiceCollection();

        services.AddGlobalSettingsServices(
            BuildConfiguration(new()
            {
                { "GlobalSettings:SelfHosted", "false" },
                { "developSelfHosted", "true" },
                { "Dev:SelfHostOverride:GlobalSettings:SelfHosted", "true" },
            }),
            BuildEnvironment("Development"));

        using var provider = services.BuildServiceProvider();
        Assert.True(provider.GetRequiredService<IOptions<SelfHostDetails>>().Value.SelfHosted);
    }

    [Fact]
    public void AddGlobalSettings_WithDevSelfHostOverrideProvider_ReportsSelfHostedFromOverride()
    {
        using var host = BuildHostWithDevSelfHostOverride(sourceAddedAfterward: null, new()
        {
            { "Dev:SelfHostOverride:GlobalSettings:SelfHosted", "true" },
        });

        Assert.True(host.Services.GetRequiredService<IOptions<SelfHostDetails>>().Value.SelfHosted);
    }

    [Fact]
    public void AddGlobalSettingsAndAddGlobalSettingsServices_RegisterSelfHostDetailsServicesOnce()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(BuildConfiguration());
        services.AddSingleton(BuildEnvironment("Production"));

        services.AddGlobalSettings();
        services.AddGlobalSettings();
        services.AddGlobalSettingsServices(BuildConfiguration(), BuildEnvironment("Production"));

        Assert.Single(services, sd => sd.ServiceType == typeof(IConfigureOptions<SelfHostDetails>));
        Assert.Single(services, sd => sd.ServiceType == typeof(IValidateOptions<SelfHostDetails>));
    }

    [Fact]
    public void AddGlobalSettings_SelfHostDetailsOverriddenToDisagree_FailsValidation()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(BuildConfiguration(new()
        {
            { "GlobalSettings:SelfHosted", "true" },
        }));
        services.AddSingleton(BuildEnvironment("Production"));

        services.AddGlobalSettings();
        services.Configure<SelfHostDetails>(details => details.MakeCloud());

        using var provider = services.BuildServiceProvider();
        var exception = Assert.Throws<OptionsValidationException>(
            () => provider.GetRequiredService<IOptions<SelfHostDetails>>().Value);
        Assert.Contains("IBitwardenEnvironment.SelfHosted is False but GlobalSettings.SelfHosted is True",
            exception.Message);
    }

    [Fact]
    public async Task AddGlobalSettings_SelfHostDetailsOverriddenToDisagree_FailsHostStartup()
    {
        using var host = new HostBuilder()
            .ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                { "GlobalSettings:SelfHosted", "true" },
            }))
            .ConfigureServices(services =>
            {
                services.AddGlobalSettings();
                services.Configure<SelfHostDetails>(details => details.MakeCloud());
            })
            .Build();

        await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync());
    }

    [Fact]
    public async Task AddGlobalSettings_SelfHostDetailsAgree_StartsHost()
    {
        using var host = new HostBuilder()
            .ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                { "GlobalSettings:SelfHosted", "true" },
            }))
            .ConfigureServices(services => services.AddGlobalSettings())
            .Build();

        await host.StartAsync();
        await host.StopAsync();
    }

    private static IHost BuildHostWithDevSelfHostOverride(
        Dictionary<string, string?>? sourceAddedAfterward,
        Dictionary<string, string?>? additionalBaseValues = null)
    {
        var baseValues = new Dictionary<string, string?>
        {
            { "GlobalSettings:SiteName", "base" },
            { "developSelfHosted", "true" },
            { "Dev:SelfHostOverride:GlobalSettings:SiteName", "override" },
        };

        foreach (var (key, value) in additionalBaseValues ?? [])
        {
            baseValues[key] = value;
        }

        return new HostBuilder()
            .UseEnvironment("Development")
            .ConfigureAppConfiguration(config => config.AddInMemoryCollection(baseValues))
            .ConfigureDevSelfHostOverride()
            .ConfigureAppConfiguration(config =>
            {
                if (sourceAddedAfterward is not null)
                {
                    config.AddInMemoryCollection(sourceAddedAfterward);
                }
            })
            .ConfigureServices(services => services.AddGlobalSettings())
            .Build();
    }

    private static IConfiguration BuildConfiguration(Dictionary<string, string?>? values = null)
    {
        return new ConfigurationBuilder()
            .AddInMemoryCollection(values ?? new Dictionary<string, string?>())
            .Build();
    }

    private static IHostEnvironment BuildEnvironment(string environmentName)
    {
        var env = Substitute.For<IHostEnvironment>();
        env.EnvironmentName = environmentName;
        return env;
    }
}
