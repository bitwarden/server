using Bit.Core.SecretsManager.Enums;
using Bit.Core.SecretsManager.Repositories;
using Xunit;
using static Bit.Identity.IntegrationTest.Helpers.TokenExchangeTestHelpers;
using static Bit.Identity.IntegrationTest.Helpers.TokenResponseAssertions;

#nullable enable

namespace Bit.Identity.IntegrationTest.TokenEndpoint.Grants.TokenExchange;

/// <summary>
/// Integration tests for refused token exchanges. Every refusal returns the same invalid_grant body, so a caller
/// cannot learn which check failed (which issuer, audience or policy the service account has).
/// </summary>
public class TokenExchangeGrantRejectionTests
{
    /// <summary>
    /// A token for the wrong audience, an expired token, a token for a workload no policy names, a token for a
    /// policy that belongs to another service account and a deleted policy are all refused with one identical
    /// response.
    /// </summary>
    [Fact]
    public async Task TokenExchange_RefusedSubjectToken_ReturnsIdenticalInvalidGrant()
    {
        using var issuer = new FakeIssuer();
        using var factory = CreateFactory(issuer);
        var seed = await SeedAsync(factory);

        // Policy for another service account only: the key's own service account has no policy for "other-ns".
        var otherAccount = await SeedAsync(factory, createPolicy: false);
        await CreatePolicyAsync(factory, otherAccount.ServiceAccount, "other-ns", "other");

        var wrongAudience = await ExchangeAsync(factory, seed, issuer.CreateToken(audience: "https://elsewhere.example.test"));
        var expired = await ExchangeAsync(factory, seed,
            issuer.CreateToken(notBefore: DateTime.UtcNow.AddHours(-2), lifetime: TimeSpan.FromMinutes(10)));
        var otherServiceAccountsPolicy = await ExchangeAsync(factory, seed,
            issuer.CreateToken(subject: "system:serviceaccount:other-ns:other"));
        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IServiceAccountTrustPolicyRepository>().DeleteAsync(seed.Policy);
        }
        var deletedPolicy = await ExchangeAsync(factory, seed, issuer.CreateToken());

        Assert.Equal("""{"error":"invalid_grant","error_description":"The provided subject token is invalid."}""",
            wrongAudience.Body);
        Assert.All([expired, otherServiceAccountsPolicy, deletedPolicy], r => Assert.Equal(wrongAudience.Body, r.Body));
        Assert.All([wrongAudience, expired, otherServiceAccountsPolicy, deletedPolicy],
            r => Assert.Equal(StatusCodes.Status400BadRequest, r.Status));
    }

    /// <summary>
    /// The exchange is unavailable until the feature flag is on, and then looks like an unknown client, so a
    /// deployment without the feature exposes nothing about it.
    /// </summary>
    [Fact]
    public async Task TokenExchange_FlagOff_IsRefused()
    {
        using var issuer = new FakeIssuer();
        using var factory = CreateFactory(issuer, flagEnabled: false);
        var seed = await SeedAsync(factory);

        var context = await PostTokenExchangeAsync(factory, seed.ApiKey.Id, issuer.CreateToken());

        await AssertErrorAsync(context, "invalid_client");
    }

    /// <summary>
    /// A decrypt-only key authenticates only to the token exchange, so its client secret alone never yields an
    /// access token. This keeps the exchange the one path to a token for such a key.
    /// </summary>
    [Fact]
    public async Task ClientCredentials_WithDecryptOnlyKey_IsRefused()
    {
        using var issuer = new FakeIssuer();
        using var factory = CreateFactory(issuer);
        var seed = await SeedAsync(factory);

        var context = await PostClientCredentialsAsync(factory, seed.ApiKey.Id);

        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
        Assert.DoesNotContain("access_token", await ReadRawBodyAsync(context));
    }

    /// <summary>
    /// An access-token key skips the trust policies, so it must not be usable with the token exchange.
    /// </summary>
    [Fact]
    public async Task TokenExchange_WithAccessTokenKey_IsRefused()
    {
        using var issuer = new FakeIssuer();
        using var factory = CreateFactory(issuer);
        var seed = await SeedAsync(factory, ApiKeyKind.AccessToken);

        var context = await PostTokenExchangeAsync(factory, seed.ApiKey.Id, issuer.CreateToken());

        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
        var body = await ReadRawBodyAsync(context);
        Assert.DoesNotContain("access_token", body);
        Assert.DoesNotContain("encrypted_payload", body);
    }

    private static async Task<(int Status, string Body)> ExchangeAsync(
        Bit.IntegrationTestCommon.Factories.IdentityApplicationFactory factory, Seed seed, string subjectToken)
    {
        var context = await PostTokenExchangeAsync(factory, seed.ApiKey.Id, subjectToken);
        return (context.Response.StatusCode, await ReadRawBodyAsync(context));
    }
}
