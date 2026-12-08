using System.Text.Json;
using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models;
using Bit.Core.Auth.Models.Api.Request.Accounts;
using Bit.Core.Auth.Models.Api.Response.Accounts;
using Bit.Core.Auth.Repositories;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Test.Auth.AutoFixture;
using Bit.Core.Utilities;
using Bit.IntegrationTestCommon.Factories;
using Bit.Test.Common.AutoFixture.Attributes;
using Bit.Test.Common.Fakes;
using Bit.Test.Common.Helpers;
using Duende.IdentityModel;
using Fido2NetLib;
using Fido2NetLib.Objects;
using Xunit;
using static Bit.Identity.IntegrationTest.Helpers.TwoFactorLoginTestHelpers;

namespace Bit.Identity.IntegrationTest.TokenEndpoint;

/// <summary>
/// End-to-end coverage of <c>globalSettings:fido2:allowedAlgorithms</c> for WebAuthn assertions: passkey login
/// (the "webauthn" grant) and WebAuthn two-factor login. Each case without an allowlist is a control that shows
/// the same EdDSA key passes, so the allowlist alone causes the rejection. No Fido2NetLib mocking:
/// <see cref="FakeWebAuthnAuthenticator"/> makes real ES256 and EdDSA signatures.
/// </summary>
public class WebAuthnAlgorithmPolicyTests
{
    private const string _rpId = "localhost";
    private const string _origin = "https://localhost:8080";
    private const string _restrictedAllowlist = "ES256,RS256";
    private const string _invalidTwoFactorTokenMessage = "Two-step token is invalid. Try again.";

    private static readonly KeysRequestModel _testAccountKeys = new()
    {
        AccountKeys = null,
        PublicKey = "public-key",
        EncryptedPrivateKey = "encrypted-private-key",
    };

    [Theory]
    [BitAutoData(_restrictedAllowlist, COSE.Algorithm.ES256, true)]
    [BitAutoData(_restrictedAllowlist, COSE.Algorithm.EdDSA, false)]
    [BitAutoData((string?)null, COSE.Algorithm.EdDSA, true)]
    [RegisterFinishRequestModelCustomize]
    public async Task PasskeyLogin_AlgorithmAllowlist_IssuesTokenOnlyForAllowedAlgorithm(string? allowedAlgorithms,
        COSE.Algorithm algorithm, bool expectAllowed, RegisterFinishRequestModel requestModel)
    {
        // Arrange
        using var factory = CreateFactory(allowedAlgorithms);
        requestModel.UserAsymmetricKeys = _testAccountKeys;
        var user = await factory.RegisterNewIdentityFactoryUserAsync(requestModel);
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: algorithm);
        await SeedPasskeyAsync(factory, user.Id, authenticator);
        var client = factory.CreateClient();

        var optionsResponse = await client.GetAsync("/accounts/webauthn/assertion-options");
        Assert.True(optionsResponse.IsSuccessStatusCode);
        var options = await optionsResponse.Content.ReadFromJsonAsync<WebAuthnLoginAssertionOptionsResponseModel>();
        Assert.NotNull(options);
        var assertion = authenticator.MakeAssertion(options.Options.Challenge, _rpId, _origin,
            userHandle: user.Id.ToByteArray());

        // Act
        var response = await client.PostAsync("/connect/token", BuildPasskeyTokenRequest(options.Token,
            JsonSerializer.Serialize(assertion)));

        // Assert
        var content = await response.Content.ReadAsStringAsync();
        Assert.Equal(expectAllowed, response.IsSuccessStatusCode);
        Assert.Equal(expectAllowed, content.Contains("access_token"));
        if (!expectAllowed)
        {
            Assert.Contains(OidcConstants.TokenErrors.InvalidGrant, content);
        }
    }

    /// <summary>
    /// The two-factor challenge offers only keys with an allowed algorithm. A response from a disallowed key is still
    /// rejected, because the client can answer with any registered key.
    /// </summary>
    [Fact]
    public async Task TwoFactorLogin_WithAllowlist_OffersOnlyAllowedKeysAndRejectsEdDsa()
    {
        // Arrange
        using var factory = CreateFactory(_restrictedAllowlist);
        using var allowedAuthenticator = new FakeWebAuthnAuthenticator();
        using var disallowedAuthenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.EdDSA);
        var email = NewUniqueEmail();
        await CreateUserAsync(factory, email, BuildTwoFactorProvidersJson(allowedAuthenticator, disallowedAuthenticator));

        // Act
        var challenge = await GetTwoFactorChallengeAsync(factory, email);
        var disallowedAssertion = disallowedAuthenticator.MakeAssertion(challenge.Challenge, _rpId, _origin,
            userHandle: null);
        var loginContext = await factory.ContextFromPasswordWithTwoFactorAsync(email, TestPassword,
            twoFactorProviderType: ProviderKey(TwoFactorProviderType.WebAuthn),
            twoFactorToken: FakeWebAuthnAuthenticator.MakeWebClientTokenString(disallowedAssertion));

        // Assert
        var offered = Assert.Single(challenge.AllowCredentials);
        Assert.Equal(allowedAuthenticator.CredentialId, offered.Id);
        using var body = await AssertHelper.AssertResponseTypeIs<JsonDocument>(loginContext);
        Assert.False(body.RootElement.TryGetProperty("access_token", out _));
        var errorModel = AssertHelper.AssertJsonProperty(body.RootElement, "ErrorModel", JsonValueKind.Object);
        Assert.Equal(_invalidTwoFactorTokenMessage,
            AssertHelper.AssertJsonProperty(errorModel, "Message", JsonValueKind.String).GetString());
    }

    [Theory]
    [InlineData(_restrictedAllowlist, COSE.Algorithm.ES256)]
    [InlineData(null, COSE.Algorithm.EdDSA)]
    public async Task TwoFactorLogin_AllowedAlgorithm_IssuesToken(string? allowedAlgorithms, COSE.Algorithm algorithm)
    {
        // Arrange
        using var factory = CreateFactory(allowedAlgorithms);
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: algorithm);
        var email = NewUniqueEmail();
        await CreateUserAsync(factory, email, BuildTwoFactorProvidersJson(authenticator));

        // Act
        var challenge = await GetTwoFactorChallengeAsync(factory, email);
        var assertion = authenticator.MakeAssertion(challenge.Challenge, _rpId, _origin, userHandle: null);
        var loginContext = await factory.ContextFromPasswordWithTwoFactorAsync(email, TestPassword,
            twoFactorProviderType: ProviderKey(TwoFactorProviderType.WebAuthn),
            twoFactorToken: FakeWebAuthnAuthenticator.MakeWebClientTokenString(assertion));

        // Assert
        Assert.Equal(authenticator.CredentialId, Assert.Single(challenge.AllowCredentials).Id);
        using var body = await AssertHelper.AssertResponseTypeIs<JsonDocument>(loginContext);
        Assert.NotNull(AssertHelper.AssertJsonProperty(body.RootElement, "access_token", JsonValueKind.String)
            .GetString());
    }

    /// <param name="allowedAlgorithms">Comma-separated algorithm names, or <c>null</c> for no allowlist.</param>
    private static IdentityApplicationFactory CreateFactory(string? allowedAlgorithms)
    {
        var factory = new IdentityApplicationFactory();
        var names = allowedAlgorithms?.Split(',') ?? [];
        for (var i = 0; i < names.Length; i++)
        {
            factory.UpdateConfiguration($"globalSettings:fido2:allowedAlgorithms:{i}", names[i]);
        }

        return factory;
    }

    private static async Task SeedPasskeyAsync(
        IdentityApplicationFactory factory, Guid userId, FakeWebAuthnAuthenticator authenticator)
    {
        await factory.GetService<IWebAuthnCredentialRepository>().CreateAsync(new WebAuthnCredential
        {
            UserId = userId,
            Name = "test-credential",
            CredentialId = CoreHelpers.Base64UrlEncode(authenticator.CredentialId),
            PublicKey = CoreHelpers.Base64UrlEncode(authenticator.GetCosePublicKey()),
            Counter = 0,
            Type = "none",
            AaGuid = Guid.Empty,
            SupportsPrf = false,
        });
    }

    private static string BuildTwoFactorProvidersJson(params FakeWebAuthnAuthenticator[] authenticators)
    {
        var metaData = new Dictionary<string, object>();
        for (var i = 0; i < authenticators.Length; i++)
        {
            metaData[$"Key{i + 1}"] = new TwoFactorProvider.WebAuthnData
            {
                Name = $"Key {i + 1}",
                Descriptor = new PublicKeyCredentialDescriptor(authenticators[i].CredentialId),
                PublicKey = authenticators[i].GetCosePublicKey(),
                UserHandle = Guid.NewGuid().ToByteArray(),
                SignatureCounter = 0,
                CredType = "none",
                RegDate = DateTime.UtcNow,
                AaGuid = Guid.Empty,
            };
        }

        var user = new User();
        user.SetTwoFactorProviders(new Dictionary<TwoFactorProviderType, TwoFactorProvider>
        {
            [TwoFactorProviderType.WebAuthn] = new() { Enabled = true, MetaData = metaData },
        });
        return user.TwoFactorProviders!;
    }

    private static async Task<AssertionOptions> GetTwoFactorChallengeAsync(
        IdentityApplicationFactory factory, string email)
    {
        var challengeContext = await factory.ContextFromPasswordAsync(email, TestPassword);
        using var challengeBody = await AssertHelper.AssertResponseTypeIs<JsonDocument>(challengeContext);
        var providers = AssertHelper.AssertJsonProperty(challengeBody.RootElement, "TwoFactorProviders2",
            JsonValueKind.Object);
        Assert.True(providers.TryGetProperty(ProviderKey(TwoFactorProviderType.WebAuthn), out var webAuthnOptions));
        return AssertionOptions.FromJson(webAuthnOptions.GetRawText());
    }

    private static FormUrlEncodedContent BuildPasskeyTokenRequest(string token, string deviceResponse) =>
        new(new Dictionary<string, string>
        {
            { OidcConstants.TokenRequest.GrantType, "webauthn" },
            { OidcConstants.TokenRequest.ClientId, "web" },
            { "scope", "api offline_access" },
            { "deviceIdentifier", IdentityApplicationFactory.DefaultDeviceIdentifier },
            { "deviceType", ((int)DeviceType.ChromeBrowser).ToString() },
            { "deviceName", "chrome" },
            { "token", token },
            { "deviceResponse", deviceResponse },
        });
}
