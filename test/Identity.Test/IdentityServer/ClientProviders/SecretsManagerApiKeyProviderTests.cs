using Bit.Core;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.Auth.Identity;
using Bit.Core.Repositories;
using Bit.Core.SecretsManager.Models.Data;
using Bit.Core.SecretsManager.Enums;
using Bit.Core.SecretsManager.Repositories;
using Bit.Core.Settings;
using Bit.Identity.IdentityServer.Enums;
using Duende.IdentityServer.Models;
using Bit.Identity.IdentityServer.ClientProviders;
using Duende.IdentityModel;
using Microsoft.AspNetCore.Http;
using NSubstitute;
using Xunit;

namespace Bit.Identity.Test.IdentityServer.ClientProviders;

public class SecretsManagerApiKeyProviderTests
{
    private readonly IApiKeyRepository _apiKeyRepository;
    private readonly IOrganizationRepository _organizationRepository;
    private readonly Bitwarden.Server.Sdk.Features.IFeatureService _featureService;
    private readonly GlobalSettings _globalSettings;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly SecretsManagerApiKeyProvider _sut;

    public SecretsManagerApiKeyProviderTests()
    {
        _apiKeyRepository = Substitute.For<IApiKeyRepository>();
        _organizationRepository = Substitute.For<IOrganizationRepository>();

        _featureService = Substitute.For<Bitwarden.Server.Sdk.Features.IFeatureService>();
        _globalSettings = new GlobalSettings();

        _httpContextAccessor = new HttpContextAccessor();
        _sut = new SecretsManagerApiKeyProvider(_apiKeyRepository, _organizationRepository, _featureService,
            _globalSettings, _httpContextAccessor);
    }

    private void SetGrantType(string grantType)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "POST";
        context.Request.ContentType = "application/x-www-form-urlencoded";
        context.Request.Body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(
            $"grant_type={Uri.EscapeDataString(grantType)}"));
        _httpContextAccessor.HttpContext = context;
    }

    [Fact]
    public async Task GetAsync_DecryptOnlyKey_ReadsKeyOnceAndNeverReadsOrganization()
    {
        var apiKey = SetupApiKey(Guid.NewGuid(), Guid.NewGuid(), kind: ApiKeyKind.DecryptOnly);
        _featureService.IsEnabled(FeatureFlagKeys.SmOidcWorkloadIdentity).Returns(true);
        SetGrantType(CustomGrantTypes.TokenExchange);

        var client = await _sut.GetAsync(apiKey.Id.ToString());

        Assert.NotNull(client);
        Assert.Equal("encrypted-payload", client.Properties[SecretsManagerApiKeyProvider.TokenExchangePayloadProperty]);
        await _apiKeyRepository.Received(1).GetDetailsByIdAsync(apiKey.Id);
        await _organizationRepository.DidNotReceiveWithAnyArgs().GetByIdAsync(default);
    }

    [Fact]
    public async Task GetAsync_AccessTokenKey_ReadsKeyOnce()
    {
        var organizationId = Guid.NewGuid();
        var apiKey = SetupApiKey(Guid.NewGuid(), organizationId);
        SetupOrganization(organizationId, useSecretsManager: true, enabled: true);
        SetGrantType("client_credentials");

        Assert.NotNull(await _sut.GetAsync(apiKey.Id.ToString()));
        await _apiKeyRepository.Received(1).GetDetailsByIdAsync(apiKey.Id);
    }

    [Fact]
    public async Task GetAsync_AccessTokenKeyUsedForTokenExchange_IsUnknownClient()
    {
        var organizationId = Guid.NewGuid();
        var apiKey = SetupApiKey(Guid.NewGuid(), organizationId);
        SetupOrganization(organizationId, useSecretsManager: true, enabled: true);
        _featureService.IsEnabled(FeatureFlagKeys.SmOidcWorkloadIdentity).Returns(true);
        SetGrantType(CustomGrantTypes.TokenExchange);

        Assert.Null(await _sut.GetAsync(apiKey.Id.ToString()));
        await _apiKeyRepository.Received(1).GetDetailsByIdAsync(apiKey.Id);
    }

    [Fact]
    public async Task GetAsync_DecryptOnlyKeyUsedForClientCredentials_IsUnknownClient()
    {
        var apiKey = SetupApiKey(Guid.NewGuid(), Guid.NewGuid(), kind: ApiKeyKind.DecryptOnly);
        _featureService.IsEnabled(FeatureFlagKeys.SmOidcWorkloadIdentity).Returns(true);
        SetGrantType("client_credentials");

        Assert.Null(await _sut.GetAsync(apiKey.Id.ToString()));
        await _apiKeyRepository.Received(1).GetDetailsByIdAsync(apiKey.Id);
    }

    [Fact]
    public async Task GetAsync_ServiceAccountKey_ReturnsServiceAccountClient()
    {
        var serviceAccountId = Guid.NewGuid();
        var organizationId = Guid.NewGuid();
        var apiKey = SetupApiKey(serviceAccountId, organizationId);
        SetupOrganization(organizationId, useSecretsManager: true, enabled: true);

        var client = await _sut.GetAsync(apiKey.Id.ToString());

        Assert.NotNull(client);
        Assert.Equal(apiKey.Id.ToString(), client.ClientId);
        var claims = client.Claims.ToDictionary(c => c.Type, c => c.Value);
        Assert.Equal(serviceAccountId.ToString(), claims[JwtClaimTypes.Subject]);
        Assert.Equal(IdentityClientType.ServiceAccount.ToString(), claims[Claims.Type]);
        Assert.Equal(organizationId.ToString(), claims[Claims.Organization]);
        Assert.Equal([GrantType.ClientCredentials], client.AllowedGrantTypes);
        Assert.Equal(3600, client.AccessTokenLifetime);
        Assert.Equal("encrypted-payload", client.Properties["encryptedPayload"]);
    }

    [Fact]
    public async Task GetAsync_DecryptOnlyKey_BuildsTokenExchangeOnlyClient()
    {
        var serviceAccountId = Guid.NewGuid();
        var organizationId = Guid.NewGuid();
        var apiKey = SetupApiKey(serviceAccountId, organizationId, kind: ApiKeyKind.DecryptOnly);
        SetupOrganization(organizationId, useSecretsManager: true, enabled: true);
        _featureService.IsEnabled(FeatureFlagKeys.SmOidcWorkloadIdentity).Returns(true);

        var client = await _sut.GetAsync(apiKey.Id.ToString());

        Assert.NotNull(client);
        Assert.Equal(apiKey.Id.ToString(), client.ClientId);
        Assert.True(client.RequireClientSecret);
        Assert.Equal("client-secret-hash", Assert.Single(client.ClientSecrets).Value);
        Assert.Equal([CustomGrantTypes.TokenExchange], client.AllowedGrantTypes);
        Assert.Equal(900, client.AccessTokenLifetime);
        Assert.Equal(["api.secrets"], client.AllowedScopes);
        Assert.False(client.AllowOfflineAccess);
        Assert.Equal("", client.ClientClaimsPrefix);
        Assert.DoesNotContain("encryptedPayload", client.Properties.Keys);
        Assert.Equal("encrypted-payload", client.Properties[SecretsManagerApiKeyProvider.TokenExchangePayloadProperty]);
        var claims = client.Claims.ToDictionary(c => c.Type, c => c.Value);
        Assert.Equal(serviceAccountId.ToString(), claims[JwtClaimTypes.Subject]);
        Assert.Equal(IdentityClientType.ServiceAccount.ToString(), claims[Claims.Type]);
        Assert.Equal(organizationId.ToString(), claims[Claims.Organization]);
    }

    [Fact]
    public async Task GetAsync_DecryptOnlyKeyFlagOff_ReturnsNull()
    {
        var organizationId = Guid.NewGuid();
        var apiKey = SetupApiKey(Guid.NewGuid(), organizationId, kind: ApiKeyKind.DecryptOnly);
        SetupOrganization(organizationId, useSecretsManager: true, enabled: true);
        _featureService.IsEnabled(FeatureFlagKeys.SmOidcWorkloadIdentity).Returns(false);

        Assert.Null(await _sut.GetAsync(apiKey.Id.ToString()));
    }

    [Fact]
    public async Task GetAsync_DecryptOnlyKeySelfHosted_ReturnsNull()
    {
        var organizationId = Guid.NewGuid();
        var apiKey = SetupApiKey(Guid.NewGuid(), organizationId, kind: ApiKeyKind.DecryptOnly);
        SetupOrganization(organizationId, useSecretsManager: true, enabled: true);
        _featureService.IsEnabled(FeatureFlagKeys.SmOidcWorkloadIdentity).Returns(true);
        _globalSettings.SelfHosted = true;

        Assert.Null(await _sut.GetAsync(apiKey.Id.ToString()));
    }

    [Fact]
    public async Task GetAsync_KeyWithoutServiceAccount_ReturnsNullWithoutReadingOrganization()
    {
        var apiKey = SetupApiKey(serviceAccountId: null, organizationId: Guid.Empty);

        var client = await _sut.GetAsync(apiKey.Id.ToString());

        Assert.Null(client);
        await _organizationRepository.DidNotReceiveWithAnyArgs().GetByIdAsync(default);
    }

    [Fact]
    public async Task GetAsync_OrganizationNotFound_ReturnsNull()
    {
        var organizationId = Guid.NewGuid();
        var apiKey = SetupApiKey(Guid.NewGuid(), organizationId);
        _organizationRepository.GetByIdAsync(organizationId).Returns((Organization?)null);

        var client = await _sut.GetAsync(apiKey.Id.ToString());

        Assert.Null(client);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task GetAsync_OrganizationWithoutSecretsManagerOrDisabled_ReturnsNull(bool useSecretsManager,
        bool enabled)
    {
        var organizationId = Guid.NewGuid();
        var apiKey = SetupApiKey(Guid.NewGuid(), organizationId);
        SetupOrganization(organizationId, useSecretsManager, enabled);

        var client = await _sut.GetAsync(apiKey.Id.ToString());

        Assert.Null(client);
    }

    [Fact]
    public async Task GetAsync_ExpiredKey_ReturnsNull()
    {
        var organizationId = Guid.NewGuid();
        var apiKey = SetupApiKey(Guid.NewGuid(), organizationId, expireAt: DateTime.UtcNow.AddMinutes(-1));
        SetupOrganization(organizationId, useSecretsManager: true, enabled: true);

        var client = await _sut.GetAsync(apiKey.Id.ToString());

        Assert.Null(client);
    }

    [Fact]
    public async Task GetAsync_NullClientSecretHash_ReturnsNull()
    {
        var organizationId = Guid.NewGuid();
        var apiKey = SetupApiKey(Guid.NewGuid(), organizationId, clientSecretHash: null);
        SetupOrganization(organizationId, useSecretsManager: true, enabled: true);

        var client = await _sut.GetAsync(apiKey.Id.ToString());

        Assert.Null(client);
    }

    [Fact]
    public async Task GetAsync_NullEncryptedPayload_ReturnsNull()
    {
        var organizationId = Guid.NewGuid();
        var apiKey = SetupApiKey(Guid.NewGuid(), organizationId, encryptedPayload: null);
        SetupOrganization(organizationId, useSecretsManager: true, enabled: true);

        var client = await _sut.GetAsync(apiKey.Id.ToString());

        Assert.Null(client);
    }

    [Fact]
    public async Task GetAsync_PamStyleKey_ReturnsNull()
    {
        // PAM access connector keys have a secret hash and payload but no service account.
        var apiKey = SetupApiKey(serviceAccountId: null, organizationId: Guid.Empty);

        var client = await _sut.GetAsync(apiKey.Id.ToString());

        Assert.Null(client);
    }

    private ServiceAccountApiKeyDetails SetupApiKey(Guid? serviceAccountId, Guid organizationId,
        DateTime? expireAt = null, string? clientSecretHash = "client-secret-hash",
        string? encryptedPayload = "encrypted-payload", ApiKeyKind kind = ApiKeyKind.AccessToken)
    {
        var apiKey = new ServiceAccountApiKeyDetails
        {
            Id = Guid.NewGuid(),
            ServiceAccountId = serviceAccountId,
            ServiceAccountOrganizationId = organizationId,
            Name = "api-key",
            ClientSecretHash = clientSecretHash,
            Scope = "[\"api.secrets\"]",
            EncryptedPayload = encryptedPayload!,
            Key = "key",
            Kind = kind,
            ExpireAt = expireAt,
        };
        _apiKeyRepository.GetDetailsByIdAsync(apiKey.Id).Returns(apiKey);
        return apiKey;
    }

    private void SetupOrganization(Guid organizationId, bool useSecretsManager, bool enabled)
    {
        _organizationRepository.GetByIdAsync(organizationId).Returns(new Organization
        {
            Id = organizationId,
            UseSecretsManager = useSecretsManager,
            Enabled = enabled,
        });
    }
}
