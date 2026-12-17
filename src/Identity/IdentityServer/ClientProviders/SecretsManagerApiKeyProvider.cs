// FIXME: Update this file to be null safe and then delete the line below
#nullable disable

using Bit.Core.Auth.Identity;
using Bit.Core.Auth.IdentityServer;
using Bit.Core;
using Bit.Core.Repositories;
using Bit.Core.SecretsManager.Enums;
using Bit.Core.SecretsManager.Models.Data;
using Bit.Core.SecretsManager.Repositories;
using Bit.Core.Settings;
using Bit.Core.Utilities;
using Bit.Identity.IdentityServer.Enums;
using Duende.IdentityModel;
using Duende.IdentityServer.Models;

namespace Bit.Identity.IdentityServer.ClientProviders;

internal class SecretsManagerApiKeyProvider : IClientProvider
{
    public const string ApiKeyPrefix = "apikey";

    /// <summary>
    /// Client property carrying the decrypt-only key's payload to the token-exchange grant, so the grant needs no
    /// second read of the key. Deliberately not "encryptedPayload": the shared custom token request validator
    /// replaces the response with that property.
    /// </summary>
    public const string TokenExchangePayloadProperty = "tokenExchangePayload";

    /// <summary>Lifetime of the access token issued by the token-exchange grant (the session lifetime).</summary>
    public const int TokenExchangeAccessTokenLifetimeSeconds = 900;

    private readonly IApiKeyServiceAccountLoader _loader;
    private readonly Bitwarden.Server.Sdk.Features.IFeatureService _featureService;
    private readonly GlobalSettings _globalSettings;
    private readonly IHttpContextAccessor _httpContextAccessor;

    public SecretsManagerApiKeyProvider(
        IApiKeyRepository apiKeyRepository,
        IOrganizationRepository organizationRepository,
        Bitwarden.Server.Sdk.Features.IFeatureService featureService,
        GlobalSettings globalSettings,
        IHttpContextAccessor httpContextAccessor)
    {
        _loader = new ApiKeyServiceAccountLoader(apiKeyRepository, organizationRepository);
        _featureService = featureService;
        _globalSettings = globalSettings;
        _httpContextAccessor = httpContextAccessor;
    }

    public async Task<Client> GetAsync(string identifier)
    {
        if (!Guid.TryParse(identifier, out var apiKeyId))
        {
            return null;
        }

        // One read of the key, whatever the grant. This runs before the client secret is verified, so it is
        // unauthenticated work: no organization read for decrypt-only keys (the grant does that once the secret
        // has verified), and no second key read to find the other kind.
        var apiKey = await _loader.LoadKeyAsync(apiKeyId);
        if (apiKey == null)
        {
            return null;
        }

        // A key used with the wrong grant is refused as an unknown client (invalid_client), the same response as
        // a nonexistent or wrong-secret key. The grant type is only known when there is a current request.
        var requestedGrant = _httpContextAccessor.HttpContext?.Request.HasFormContentType == true
            ? CustomIpRateLimitMiddleware.ReadGrantType(
                _httpContextAccessor.HttpContext.Request.Form[OidcConstants.TokenRequest.GrantType].ToArray())
            : null;

        if (apiKey.Kind == ApiKeyKind.AccessToken)
        {
            if (requestedGrant != null && requestedGrant != OidcConstants.GrantTypes.ClientCredentials)
            {
                return null;
            }

            return await _loader.IsOrganizationUsableAsync(apiKey.ServiceAccountOrganizationId)
                ? BuildAccessTokenClient(identifier, apiKey)
                : null;
        }

        // Decrypt-only keys exist only on cloud, behind the feature flag. Otherwise they are indistinguishable
        // from an unknown client.
        if (apiKey.Kind != ApiKeyKind.DecryptOnly
            || _globalSettings.SelfHosted
            || !_featureService.IsEnabled(FeatureFlagKeys.SmOidcWorkloadIdentity)
            || (requestedGrant != null && requestedGrant != CustomGrantTypes.TokenExchange))
        {
            return null;
        }

        return BuildTokenExchangeClient(identifier, apiKey);
    }

    private static Client BuildTokenExchangeClient(string identifier, ServiceAccountApiKeyDetails apiKey)
    {
        // No "encryptedPayload" property: the shared custom token request validator would replace the response
        // with it. The token-exchange grant sets encrypted_payload itself from TokenExchangePayloadProperty.
        return new Client
        {
            ClientId = identifier,
            RequireClientSecret = true,
            ClientSecrets = { new Secret(apiKey.ClientSecretHash) },
            AllowedScopes = { ApiScopes.ApiSecrets },
            AllowedGrantTypes = { CustomGrantTypes.TokenExchange },
            AccessTokenLifetime = TokenExchangeAccessTokenLifetimeSeconds,
            Properties = new Dictionary<string, string> {
                {TokenExchangePayloadProperty, apiKey.EncryptedPayload},
            },
            AllowOfflineAccess = false,
            ClientClaimsPrefix = "",
            Claims = BuildClaims(apiKey),
        };
    }

    private static List<ClientClaim> BuildClaims(ServiceAccountApiKeyDetails apiKey) =>
    [
        new(JwtClaimTypes.Subject, apiKey.ServiceAccountId.ToString()),
        new(Claims.Type, IdentityClientType.ServiceAccount.ToString()),
        new(Claims.Organization, apiKey.ServiceAccountOrganizationId.ToString()),
    ];

    private static Client BuildAccessTokenClient(string identifier, ServiceAccountApiKeyDetails apiKey)
    {

        var client = new Client
        {
            ClientId = identifier,
            RequireClientSecret = true,
            ClientSecrets = { new Secret(apiKey.ClientSecretHash) },
            AllowedScopes = apiKey.GetScopes(),
            AllowedGrantTypes = GrantTypes.ClientCredentials,
            AccessTokenLifetime = 3600 * 1,
            ClientClaimsPrefix = null,
            Properties = new Dictionary<string, string> {
                {"encryptedPayload", apiKey.EncryptedPayload},
            },
            Claims = BuildClaims(apiKey),
        };

        return client;
    }
}
