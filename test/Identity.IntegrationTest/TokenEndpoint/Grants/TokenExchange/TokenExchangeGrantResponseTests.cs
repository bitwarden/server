using System.Text.Json;
using Bit.Core.Auth.Identity;
using Bit.Core.SecretsManager.Enums;
using Bit.Test.Common.Helpers;
using Xunit;
using static Bit.Identity.IntegrationTest.Helpers.AccessTokenAssertions;
using static Bit.Identity.IntegrationTest.Helpers.TokenExchangeTestHelpers;
using static Bit.Identity.IntegrationTest.Helpers.TokenResponseAssertions;

#nullable enable

namespace Bit.Identity.IntegrationTest.TokenEndpoint.Grants.TokenExchange;

/// <summary>
/// Integration tests for a successful token exchange: a workload that holds a decrypt-only key and a token from a
/// trusted issuer gets a short-lived Secrets Manager access token and the key's encrypted payload.
/// </summary>
public class TokenExchangeGrantResponseTests
{
    /// <summary>
    /// The response is a 15 minute access token for the Secrets Manager scope plus the encrypted payload that the
    /// SDK needs to unlock the service account. The payload is returned unchanged because the server cannot read it.
    /// </summary>
    [Fact]
    public async Task TokenExchange_ReturnsAccessTokenAndEncryptedPayload()
    {
        using var issuer = new FakeIssuer();
        using var factory = CreateFactory(issuer);
        var seed = await SeedAsync(factory);

        var context = await PostTokenExchangeAsync(factory, seed.ApiKey.Id, issuer.CreateToken());

        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        using var body = await AssertDefaultTokenBodyAsync(context, "api.secrets", expectedExpiresIn: 900);
        var root = body.RootElement;
        Assert.Equal(EncryptedPayload,
            AssertHelper.AssertJsonProperty(root, "encrypted_payload", JsonValueKind.String).GetString());
        Assert.Equal("urn:ietf:params:oauth:token-type:access_token",
            AssertHelper.AssertJsonProperty(root, "issued_token_type", JsonValueKind.String).GetString());
    }

    /// <summary>
    /// A workload that holds a decrypt-only key must not be able to stay signed in beyond the 15 minute access token.
    /// </summary>
    [Fact]
    public async Task TokenExchange_IssuesNoRefreshToken()
    {
        using var issuer = new FakeIssuer();
        using var factory = CreateFactory(issuer);
        var seed = await SeedAsync(factory);

        var context = await PostTokenExchangeAsync(factory, seed.ApiKey.Id, issuer.CreateToken());

        using var body = await AssertDefaultTokenBodyAsync(context, "api.secrets", expectedExpiresIn: 900);
        Assert.False(body.RootElement.TryGetProperty("refresh_token", out _));
    }

    /// <summary>
    /// API endpoints authorize a service account from the sub, type and organization claims. The exchanged token must
    /// carry the same unprefixed claims as the token from an access-token login, so both are treated alike.
    /// </summary>
    [Fact]
    public async Task TokenExchange_AccessTokenClaimsMatchAccessTokenLogin()
    {
        using var issuer = new FakeIssuer();
        using var factory = CreateFactory(issuer);
        var seed = await SeedAsync(factory);
        var accessTokenKey = await CreateApiKeyAsync(factory, seed.ServiceAccount, ApiKeyKind.AccessToken);

        var exchange = await PostTokenExchangeAsync(factory, seed.ApiKey.Id, issuer.CreateToken());
        using var exchangeBody = await AssertDefaultTokenBodyAsync(exchange, "api.secrets", expectedExpiresIn: 900);
        var login = await PostClientCredentialsAsync(factory, accessTokenKey.Id);
        using var loginBody = await AssertDefaultTokenBodyAsync(login, "api.secrets");

        var exchangeClaims = ReadPayload(AssertAccessTokenExists(exchangeBody.RootElement));
        var loginClaims = ReadPayload(AssertAccessTokenExists(loginBody.RootElement));
        Assert.Equal(seed.ServiceAccount.Id.ToString(),
            AssertHelper.AssertJsonProperty(exchangeClaims, "sub", JsonValueKind.String).GetString());
        foreach (var claim in new[] { "sub", Claims.Type, Claims.Organization })
        {
            Assert.Equal(
                AssertHelper.AssertJsonProperty(loginClaims, claim, JsonValueKind.String).GetString(),
                AssertHelper.AssertJsonProperty(exchangeClaims, claim, JsonValueKind.String).GetString());
        }
        Assert.Equal(seed.Organization.Id.ToString(),
            AssertHelper.AssertJsonProperty(exchangeClaims, Claims.Organization, JsonValueKind.String).GetString());
    }
}
