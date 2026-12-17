using Bit.Core.Auth.IdentityServer;
using Bit.Core.Auth.Repositories;
using Bit.Core.SecretsManager.TrustPolicies;
using Bit.Core.Settings;
using Bit.Core.Tools.Models.Data;
using Bit.Core.Utilities;
using Bit.Identity.IdentityServer;
using Bit.Identity.IdentityServer.ClientProviders;
using Bit.Identity.IdentityServer.Oidc;
using Bit.Identity.IdentityServer.RequestValidators;
using Bit.Identity.IdentityServer.RequestValidators.SendAccess;
using Bit.Identity.IdentityServer.RequestValidators.TokenExchange;
using Bit.SharedWeb.Utilities;
using Duende.IdentityServer.ResponseHandling;
using Duende.IdentityServer.Services;
using Duende.IdentityServer.Stores;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StackExchange.Redis;

namespace Bit.Identity.Utilities;

public static class ServiceCollectionExtensions
{
    public static IIdentityServerBuilder AddCustomIdentityServerServices(this IServiceCollection services,
        IWebHostEnvironment env, GlobalSettings globalSettings)
    {
        services.AddTransient<IDiscoveryResponseGenerator, DiscoveryResponseGenerator>();

        ValidateAccessTokenLifetimeOverride(globalSettings);
        ValidateSecretsManagerOidcSettings(globalSettings, env.IsDevelopment());
        services.AddSingleton<StaticClientStore>();
        services.AddTransient<IAuthorizationCodeStore, AuthorizationCodeStore>();
        services.AddTransient<IUserDecryptionOptionsBuilder, UserDecryptionOptionsBuilder>();
        services.AddTransient<IDeviceValidator, DeviceValidator>();
        services.AddTransient<IClientVersionValidator, ClientVersionValidator>();
        services.AddTransient<ITwoFactorAuthenticationValidator, TwoFactorAuthenticationValidator>();
        services.AddTransient<ISsoRequestValidator, SsoRequestValidator>();
        services.AddTransient<ILoginApprovingClientTypes, LoginApprovingClientTypes>();
        services.AddTransient<ISendAuthenticationMethodValidator<ResourcePassword>, SendPasswordRequestValidator>();
        services.AddTransient<ISendAuthenticationMethodValidator<EmailOtp>, SendEmailOtpRequestValidator>();

        var issuerUri = new Uri(globalSettings.BaseServiceUri.InternalIdentity);
        var identityServerBuilder = services
            .AddIdentityServer(options =>
            {
                options.LicenseKey = globalSettings.IdentityServer.LicenseKey;
                options.Endpoints.EnableIntrospectionEndpoint = false;
                options.Endpoints.EnableEndSessionEndpoint = false;
                options.Endpoints.EnableUserInfoEndpoint = false;
                options.Endpoints.EnableCheckSessionEndpoint = false;
                options.Endpoints.EnableTokenRevocationEndpoint = false;
                options.Endpoints.EnablePushedAuthorizationEndpoint = false;
                options.IssuerUri = $"{issuerUri.Scheme}://{issuerUri.Host}";
                if (env.IsDevelopment())
                {
                    options.Authentication.CookieSameSiteMode = Microsoft.AspNetCore.Http.SameSiteMode.Unspecified;
                }
                // Credentials that must never reach the logs, in addition to Duende's defaults.
                options.Logging.TokenRequestSensitiveValuesFilter.Add("actor_token");
                options.Logging.TokenRequestSensitiveValuesFilter.Add("actor_token_type");
                options.Logging.TokenRequestSensitiveValuesFilter.Add("subject_token");
                options.InputLengthRestrictions.UserName = 256;
                options.KeyManagement.Enabled = false;
                options.UserInteraction.LoginUrl = "/sso/Login";
            })
            .AddInMemoryCaching()
            .AddInMemoryApiResources(ApiResources.GetApiResources())
            .AddInMemoryApiScopes(ApiScopes.GetApiScopes())
            .AddCustomTokenRequestValidator<CustomTokenRequestValidator>()
            .AddProfileService<ProfileService>()
            .AddResourceOwnerValidator<ResourceOwnerPasswordValidator>()
            .AddClientStore<DynamicClientStore>()
            .AddIdentityServerCertificate(env, globalSettings)
            .AddExtensionGrantValidator<WebAuthnGrantValidator>()
            .AddExtensionGrantValidator<SendAccessGrantValidator>();

        // Duende resolves every IExtensionGrantValidator on each extension grant, so this is always registered
        // with all of its dependencies. It rejects requests unless cloud and SmOidcWorkloadIdentity is on.
        identityServerBuilder.AddExtensionGrantValidator<SecretsManagerTokenExchangeGrantValidator>();
        services.AddSingleton<ITrustPolicyEvaluator, TrustPolicyEvaluator>();
        services.AddMemoryCache();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<ITokenExchangeCounterStore>(sp =>
            sp.GetKeyedService<IConnectionMultiplexer>("rate-limiter") is { } redis
                ? new RedisTokenExchangeCounterStore(redis)
                : new MemoryTokenExchangeCounterStore(sp.GetRequiredService<IMemoryCache>()));
        services.AddSingleton<ITokenExchangeRateLimiter, TokenExchangeRateLimiter>();
        services.AddScoped<IWorkloadExchangeAuditor, WorkloadExchangeAuditor>();
        services.AddIssuerSigningKeyProvider();

        if (!globalSettings.SelfHosted)
        {
            // Only cloud instances should be able to handle installations
            services.AddClientProvider<InstallationClientProvider>("installation");
        }

        if (globalSettings.SelfHosted && CoreHelpers.SettingHasValue(globalSettings.InternalIdentityKey))
        {
            services.AddClientProvider<InternalClientProvider>("internal");
        }

        services.AddClientProvider<UserClientProvider>("user");
        services.AddClientProvider<OrganizationClientProvider>("organization");
        services.AddClientProvider<SecretsManagerApiKeyProvider>(SecretsManagerApiKeyProvider.ApiKeyPrefix);
        services.AddScoped<IApiKeyServiceAccountLoader, ApiKeyServiceAccountLoader>();
        services.AddClientProvider<PamAccessConnectorClientProvider>(
            PamAccessConnectorClientProvider.AccessConnectorPrefix);

        if (CoreHelpers.SettingHasValue(globalSettings.IdentityServer.CosmosConnectionString))
        {
            services.AddSingleton<IPersistedGrantStore>(sp =>
                new PersistedGrantStore(sp.GetRequiredKeyedService<IGrantRepository>("cosmos"),
                    g => new Core.Auth.Models.Data.GrantItem(g)));
        }
        else
        {
            services.AddTransient<IPersistedGrantStore>(sp =>
                new PersistedGrantStore(sp.GetRequiredService<IGrantRepository>(),
                    g => new Core.Auth.Entities.Grant(g)));
        }

        services.AddTransient<ICorsPolicyService, CustomCorsPolicyService>();
        return identityServerBuilder;
    }

    internal static void ValidateAccessTokenLifetimeOverride(GlobalSettings globalSettings)
    {
        var seconds = globalSettings.IdentityServer.AccessTokenLifetimeSeconds;
        if (seconds.HasValue && seconds.Value <= 0)
        {
            throw new InvalidOperationException(
                $"globalSettings:identityServer:accessTokenLifetimeSeconds must be greater than 0. Got {seconds.Value}.");
        }
    }

    internal static void ValidateSecretsManagerOidcSettings(GlobalSettings globalSettings, bool isDevelopment = false)
    {
        var o = globalSettings.SecretsManagerOidc;
        const string prefix = "globalSettings:secretsManagerOidc";

        var audience = o.ResolveAudience(globalSettings.BaseServiceUri.Identity);
        if (!Uri.TryCreate(audience, UriKind.Absolute, out var audienceUri))
        {
            throw new InvalidOperationException($"{prefix}:audience must be an absolute URL.");
        }
        if (!globalSettings.SelfHosted && !isDevelopment && audienceUri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException($"{prefix}:audience must be an https URL.");
        }

        static void Range(string name, int value, int min, int max)
        {
            if (value < min || value > max)
            {
                throw new InvalidOperationException(
                    $"{prefix}:{name} must be between {min} and {max}. Got {value}.");
            }
        }

        Range("metadataTimeoutSeconds", o.MetadataTimeoutSeconds, 1, GlobalSettings.SecretsManagerOidcSettings.MaxMetadataTimeoutSecondsLimit);
        Range("maxDocumentBytes", o.MaxDocumentBytes, 1, GlobalSettings.SecretsManagerOidcSettings.MaxDocumentBytesLimit);
        Range("refreshIntervalSeconds", o.RefreshIntervalSeconds, 1, GlobalSettings.SecretsManagerOidcSettings.MaxRefreshIntervalSecondsLimit);
        Range("maxKeyAgeSeconds", o.MaxKeyAgeSeconds, 1, GlobalSettings.SecretsManagerOidcSettings.MaxKeyAgeSecondsLimit);
        Range("clockSkewSeconds", o.ClockSkewSeconds, 0, GlobalSettings.SecretsManagerOidcSettings.MaxClockSkewSecondsLimit);
        Range("maxTokenLifetimeSeconds", o.MaxTokenLifetimeSeconds, 1, GlobalSettings.SecretsManagerOidcSettings.MaxTokenLifetimeSecondsLimit);
    }
}
