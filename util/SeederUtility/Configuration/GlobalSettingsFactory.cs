using Bit.Core.Settings;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Bit.SeederUtility.Configuration;

public static class GlobalSettingsFactory
{
    // UserSecretsId of AppHost/AppHost.csproj, which owns the top-level SelfHost switch.
    private const string AppHostUserSecretsId = "bitwarden-aspire-apphost";

    private const string OverrideSection = "dev:selfHostOverride:globalSettings";

    private static GlobalSettings? _globalSettings;

    public static SeederMode? Mode { get; set; }

    public static GlobalSettings GlobalSettings
    {
        get { return _globalSettings ??= LoadGlobalSettings(); }
    }

    private static GlobalSettings LoadGlobalSettings()
    {
        // The generic host only reads DOTNET_ENVIRONMENT, while the rest of the repo keys off
        // ASPNETCORE_ENVIRONMENT; honor both. The seeder is a local development tool, so fall
        // back to Development rather than Production so appsettings.Development.json applies.
        var environment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT")
                          ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
                          ?? Environments.Development;

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            // Resolve appsettings files next to the binary, not the caller's working directory.
            ContentRootPath = AppContext.BaseDirectory,
            EnvironmentName = environment,
        });

        var mode = Mode ?? (AppHostSelfHost() ? SeederMode.SelfHost : SeederMode.Cloud);
        if (mode == SeederMode.SelfHost)
        {
            ApplySelfHostOverride(builder.Configuration);
        }

        var settings = new GlobalSettings();
        builder.Configuration.GetSection("globalSettings").Bind(settings);

        return settings;
    }

    private static bool AppHostSelfHost()
    {
        var appHostSecrets = new ConfigurationBuilder()
            .AddUserSecrets(AppHostUserSecretsId, reloadOnChange: false)
            .Build();
        return appHostSecrets.GetValue<bool>("SelfHost");
    }

    private static void ApplySelfHostOverride(ConfigurationManager configuration)
    {
        var overrides = configuration.GetSection(OverrideSection)
            .AsEnumerable(makePathsRelative: true)
            .Where(kvp => kvp.Value is not null)
            .Select(kvp => new KeyValuePair<string, string?>(
                ConfigurationPath.Combine("globalSettings", kvp.Key), kvp.Value))
            .ToList();

        if (overrides.Count == 0)
        {
            throw new InvalidOperationException(
                $"Self-host mode is active but no '{OverrideSection}' values were found in configuration " +
                "(user secrets 'bitwarden-seeder-utility' or environment variables).");
        }

        // Added last so these take precedence over every other source.
        configuration.AddInMemoryCollection(overrides);
        // Self-host settings only make sense with the self-hosted flag on.
        configuration.AddInMemoryCollection([new("globalSettings:selfHosted", "true")]);
    }
}
