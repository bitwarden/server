using Bit.Core.Auth.Identity.ExternalJwt;
using Bit.Core.Auth.Services;
using Bit.Core.Settings;
using Bit.Core.Utilities;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Bit.Identity.IdentityServer.Oidc;

public static class IssuerSigningKeyServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="IIssuerSigningKeyProvider"/>, <see cref="IExternalJwtValidator"/> with an SSRF-protected, non-redirecting HTTP client.
    /// </summary>
    public static IServiceCollection AddIssuerSigningKeyProvider(this IServiceCollection services,
        Action<IssuerSigningKeyOptions>? configure = null)
    {
        // Bound from GlobalSettings.SecretsManagerOidc; startup validates the ranges.
        var options = services.AddOptions<IssuerSigningKeyOptions>()
            .Configure<GlobalSettings>((o, gs) =>
            {
                var s = gs.SecretsManagerOidc;
                o.Timeout = TimeSpan.FromSeconds(s.MetadataTimeoutSeconds);
                o.MaxResponseBytes = s.MaxDocumentBytes;
                o.AutomaticRefreshInterval = TimeSpan.FromSeconds(s.RefreshIntervalSeconds);
                o.MaxKeyAge = TimeSpan.FromSeconds(s.MaxKeyAgeSeconds);
            });
        if (configure != null)
        {
            options.Configure(configure);
        }

        services.AddOptions<ExternalJwtValidatorOptions>()
            .Configure<GlobalSettings>((o, gs) =>
            {
                o.ClockSkew = TimeSpan.FromSeconds(gs.SecretsManagerOidc.ClockSkewSeconds);
                o.MaxLifetime = TimeSpan.FromSeconds(gs.SecretsManagerOidc.MaxTokenLifetimeSeconds);
            });
        services.TryAddSingleton<IExternalJwtValidator>(sp => new ExternalJwtValidator(
            sp.GetRequiredService<IIssuerSigningKeyProvider>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<ExternalJwtValidatorOptions>>().Value));

        services.AddHttpClient(IssuerSigningKeyProvider.HttpClientName, (sp, client) =>
        {
            client.Timeout = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<IssuerSigningKeyOptions>>()
                .Value.Timeout;
        }).AddSsrfProtection(followRedirects: false);

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IIssuerSigningKeyProvider, IssuerSigningKeyProvider>();
        return services;
    }
}
