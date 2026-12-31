using Bit.Core.Settings;
using Bit.SharedWeb.Utilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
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

    private static IHost BuildHostWithDevSelfHostOverride(Dictionary<string, string?>? sourceAddedAfterward)
    {
        return new HostBuilder()
            .UseEnvironment("Development")
            .ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                { "GlobalSettings:SiteName", "base" },
                { "developSelfHosted", "true" },
                { "Dev:SelfHostOverride:GlobalSettings:SiteName", "override" },
            }))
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
