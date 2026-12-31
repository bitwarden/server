using System.Text.Json;
using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models;
using Bit.Core.Auth.Models.Api.Request.Accounts;
using Bit.Core.Auth.Models.Api.Response.Accounts;
using Bit.Core.Auth.Repositories;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Repositories;
using Bit.Core.Test.Auth.AutoFixture;
using Bit.Core.Utilities;
using Bit.IntegrationTestCommon.Factories;
using Bit.Test.Common.AutoFixture.Attributes;
using Bit.Test.Common.Constants;
using Bit.Test.Common.Fakes;
using Bit.Test.Common.Helpers;
using Duende.IdentityModel;
using Fido2NetLib;
using Fido2NetLib.Objects;
using OtpNet;
using Xunit;
using static Bit.Identity.IntegrationTest.Helpers.TwoFactorLoginTestHelpers;

namespace Bit.Identity.IntegrationTest.TokenEndpoint;

/// <summary>
/// End-to-end coverage of <c>globalSettings:fido2:allowedAlgorithms</c> for WebAuthn assertions: passkey login
/// (the "webauthn" grant) and WebAuthn two-factor login. Each case without an allowlist is a control that shows
/// the same EdDSA key passes, so the allowlist alone causes the rejection. The allowlisted host allows every
/// algorithm except EdDSA. Both hosts are shared by all tests in this class. No Fido2NetLib mocking:
/// <see cref="FakeWebAuthnAuthenticator"/> makes a real signature for each algorithm.
/// </summary>
public class WebAuthnAlgorithmPolicyTests :
    IClassFixture<WebAuthnAlgorithmPolicyTests.RestrictedIdentityApplicationFactory>,
    IClassFixture<WebAuthnAlgorithmPolicyTests.DefaultIdentityApplicationFactory>
{
    private const string _rpId = "localhost";
    private const string _origin = "https://localhost:8080";
    private const string _invalidTwoFactorTokenMessage = "Two-step token is invalid. Try again.";

    private readonly RestrictedIdentityApplicationFactory _restrictedFactory;
    private readonly DefaultIdentityApplicationFactory _defaultFactory;

    /// <summary>
    /// An Identity host with an allowlist of every algorithm except EdDSA.
    /// </summary>
    public class RestrictedIdentityApplicationFactory : IdentityApplicationFactory
    {
        public RestrictedIdentityApplicationFactory()
        {
            var algorithms = WebAuthnCredentialAlgorithmTestCases.AllAlgorithmsExceptEdDsa;
            for (var i = 0; i < algorithms.Count; i++)
            {
                UpdateConfiguration($"globalSettings:fido2:allowedAlgorithms:{i}", algorithms[i].ToString());
            }
        }
    }

    /// <summary>
    /// An Identity host without an allowlist.
    /// </summary>
    public class DefaultIdentityApplicationFactory : IdentityApplicationFactory;

    public WebAuthnAlgorithmPolicyTests(
        RestrictedIdentityApplicationFactory restrictedFactory,
        DefaultIdentityApplicationFactory defaultFactory)
    {
        _restrictedFactory = restrictedFactory;
        _defaultFactory = defaultFactory;
    }

    /// <summary>
    /// Cases of (host has the allowlist, passkey algorithm, login is expected to succeed). With the allowlist, each
    /// algorithm except EdDSA signs in and EdDSA is rejected. Without the allowlist, EdDSA signs in.
    /// </summary>
    public static TheoryData<bool, COSE.Algorithm, bool> PasskeyLoginCases()
    {
        var cases = new TheoryData<bool, COSE.Algorithm, bool>();
        foreach (var algorithm in WebAuthnCredentialAlgorithmTestCases.AllAlgorithmsExceptEdDsa)
        {
            cases.Add(true, algorithm, true);
        }

        cases.Add(true, COSE.Algorithm.EdDSA, false);
        cases.Add(false, COSE.Algorithm.EdDSA, true);
        return cases;
    }

    /// <summary>
    /// Cases of (host has the allowlist, key algorithm) for a two-step login that must succeed. With the allowlist,
    /// each algorithm except EdDSA. Without the allowlist, EdDSA.
    /// </summary>
    public static TheoryData<bool, COSE.Algorithm> TwoFactorLoginCases()
    {
        var cases = new TheoryData<bool, COSE.Algorithm>();
        foreach (var algorithm in WebAuthnCredentialAlgorithmTestCases.AllAlgorithmsExceptEdDsa)
        {
            cases.Add(true, algorithm);
        }

        cases.Add(false, COSE.Algorithm.EdDSA);
        return cases;
    }

    private static readonly KeysRequestModel _testAccountKeys = new()
    {
        AccountKeys = null,
        PublicKey = "public-key",
        EncryptedPrivateKey = "encrypted-private-key",
    };

    [Theory]
    [BitMemberAutoData(nameof(PasskeyLoginCases))]
    [RegisterFinishRequestModelCustomize]
    public async Task PasskeyLogin_AlgorithmAllowlist_IssuesTokenOnlyForAllowedAlgorithm(bool withAllowlist,
        COSE.Algorithm algorithm, bool expectAllowed, RegisterFinishRequestModel requestModel)
    {
        // Arrange
        IdentityApplicationFactory factory = withAllowlist ? _restrictedFactory : _defaultFactory;
        // The hosts are shared, so each user needs its own email.
        requestModel.Email = NewUniqueEmail();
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
    /// A PRF passkey login has the ED flag and an <c>hmac-secret</c> output in the authenticator data. With the
    /// allowlist, the server accepts the login and returns the PRF decryption keys of the credential.
    /// </summary>
    [Theory, BitAutoData]
    [RegisterFinishRequestModelCustomize]
    public async Task PasskeyLogin_WithAllowlist_PrfCredentialWithExtensionData_ReturnsPrfDecryptionOption(
        RegisterFinishRequestModel requestModel)
    {
        // Arrange
        IdentityApplicationFactory factory = _restrictedFactory;
        using var authenticator = new FakeWebAuthnAuthenticator();
        var (user, options) = await ArrangePasskeyLoginAsync(factory, requestModel, authenticator, supportsPrf: true);
        var assertion = authenticator.MakeAssertion(options.Options.Challenge, _rpId, _origin,
            userHandle: user.Id.ToByteArray(), withPrfExtension: true);

        // Act
        var response = await factory.CreateClient().PostAsync("/connect/token",
            BuildPasskeyTokenRequest(options.Token, JsonSerializer.Serialize(assertion)));

        // Assert
        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, content);
        using var body = JsonDocument.Parse(content);
        AssertHelper.AssertJsonProperty(body.RootElement, "access_token", JsonValueKind.String);
        var decryptionOptions = AssertHelper.AssertJsonProperty(body.RootElement, "UserDecryptionOptions",
            JsonValueKind.Object);
        var prfOption = AssertHelper.AssertJsonProperty(decryptionOptions, "WebAuthnPrfOption", JsonValueKind.Object);
        Assert.Equal(TestEncryptionConstants.AES256_CBC_HMAC_Encstring,
            AssertHelper.AssertJsonProperty(prfOption, "EncryptedUserKey", JsonValueKind.String).GetString());
        Assert.Equal(CoreHelpers.Base64UrlEncode(authenticator.CredentialId),
            AssertHelper.AssertJsonProperty(prfOption, "CredentialId", JsonValueKind.String).GetString());
    }

    /// <summary>
    /// With the allowlist, a PRF passkey with a disallowed algorithm does not log in, and the response does not
    /// contain its PRF decryption keys.
    /// </summary>
    [Theory, BitAutoData]
    [RegisterFinishRequestModelCustomize]
    public async Task PasskeyLogin_WithAllowlist_DisallowedPrfCredential_ReturnsNoTokenOrPrfOption(
        RegisterFinishRequestModel requestModel)
    {
        // Arrange
        IdentityApplicationFactory factory = _restrictedFactory;
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.EdDSA);
        var (user, options) = await ArrangePasskeyLoginAsync(factory, requestModel, authenticator, supportsPrf: true);
        var assertion = authenticator.MakeAssertion(options.Options.Challenge, _rpId, _origin,
            userHandle: user.Id.ToByteArray(), withPrfExtension: true);

        // Act
        var response = await factory.CreateClient().PostAsync("/connect/token",
            BuildPasskeyTokenRequest(options.Token, JsonSerializer.Serialize(assertion)));

        // Assert
        var content = await response.Content.ReadAsStringAsync();
        Assert.False(response.IsSuccessStatusCode);
        Assert.Contains(OidcConstants.TokenErrors.InvalidGrant, content);
        Assert.DoesNotContain("access_token", content);
        Assert.DoesNotContain("WebAuthnPrfOption", content);
        Assert.DoesNotContain(TestEncryptionConstants.AES256_CBC_HMAC_Encstring, content);
    }

    /// <summary>
    /// The two-factor challenge offers only keys with an allowed algorithm. A response from a disallowed key is still
    /// rejected, because the client can answer with any registered key.
    /// </summary>
    [Fact]
    public async Task TwoFactorLogin_WithAllowlist_OffersOnlyAllowedKeysAndRejectsEdDsa()
    {
        // Arrange
        IdentityApplicationFactory factory = _restrictedFactory;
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

    /// <summary>
    /// When the allowlist rejects every two-step login key of a user, the server still requires two-step login. The
    /// response lists WebAuthn without a challenge (<c>"7": null</c>), because the server has no key to offer.
    /// The allowlist must never turn off two-step login for the user.
    /// </summary>
    [Fact]
    public async Task TwoFactorLogin_WithAllowlist_OnlyDisallowedKeys_StillRequiresTwoFactor()
    {
        // Arrange
        IdentityApplicationFactory factory = _restrictedFactory;
        using var disallowedAuthenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.EdDSA);
        var email = NewUniqueEmail();
        await CreateUserAsync(factory, email, BuildTwoFactorProvidersJson(disallowedAuthenticator));

        // Act
        var context = await factory.ContextFromPasswordAsync(email, TestPassword);

        // Assert
        using var body = await AssertHelper.AssertResponseTypeIs<JsonDocument>(context);
        Assert.False(body.RootElement.TryGetProperty("access_token", out _));
        var providers = AssertHelper.AssertJsonProperty(body.RootElement, "TwoFactorProviders2", JsonValueKind.Object);
        AssertHelper.AssertJsonProperty(providers, ProviderKey(TwoFactorProviderType.WebAuthn), JsonValueKind.Null);
        var providerList = AssertHelper.AssertJsonProperty(body.RootElement, "TwoFactorProviders", JsonValueKind.Array);
        Assert.Contains(providerList.EnumerateArray(),
            p => p.GetString() == ProviderKey(TwoFactorProviderType.WebAuthn));
    }

    /// <summary>
    /// When the allowlist rejects every WebAuthn key of a user who also has an authenticator app, the user can still
    /// log in with the authenticator app.
    /// </summary>
    [Fact]
    public async Task TwoFactorLogin_WithAllowlist_OnlyDisallowedKeysAndAuthenticator_IssuesTokenWithAuthenticator()
    {
        // Arrange
        IdentityApplicationFactory factory = _restrictedFactory;
        using var disallowedAuthenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.EdDSA);
        var email = NewUniqueEmail();
        await CreateUserAsync(factory, email,
            BuildTwoFactorProvidersJson([disallowedAuthenticator], authenticatorKey: AuthenticatorKey));

        // Act
        var challengeContext = await factory.ContextFromPasswordAsync(email, TestPassword);
        var loginContext = await factory.ContextFromPasswordWithTwoFactorAsync(email, TestPassword,
            twoFactorProviderType: ProviderKey(TwoFactorProviderType.Authenticator),
            twoFactorToken: new Totp(Base32Encoding.ToBytes(AuthenticatorKey)).ComputeTotp());

        // Assert
        using var challengeBody = await AssertHelper.AssertResponseTypeIs<JsonDocument>(challengeContext);
        var providers = AssertHelper.AssertJsonProperty(challengeBody.RootElement, "TwoFactorProviders2",
            JsonValueKind.Object);
        AssertHelper.AssertJsonProperty(providers, ProviderKey(TwoFactorProviderType.WebAuthn), JsonValueKind.Null);
        Assert.True(providers.TryGetProperty(ProviderKey(TwoFactorProviderType.Authenticator), out _));
        using var loginBody = await AssertHelper.AssertResponseTypeIs<JsonDocument>(loginContext);
        AssertHelper.AssertJsonProperty(loginBody.RootElement, "access_token", JsonValueKind.String);
    }

    /// <summary>
    /// A two-step login challenge that the server saved before the allowlist was set stays in the provider metadata,
    /// because the server does not make a new challenge when it has no allowed key to offer. A response to that
    /// challenge from a disallowed key is rejected. Without the allowlist, the same response logs in, so the
    /// allowlist alone causes the rejection.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task TwoFactorLogin_StaleChallengeAndOnlyDisallowedKeys_IssuesTokenOnlyWithoutAllowlist(
        bool withAllowlist, bool expectToken)
    {
        // Arrange
        IdentityApplicationFactory factory = withAllowlist ? _restrictedFactory : _defaultFactory;
        using var disallowedAuthenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.EdDSA);
        var staleChallenge = factory.GetService<IFido2>().GetAssertionOptions(new GetAssertionOptionsParams
        {
            AllowedCredentials = [new PublicKeyCredentialDescriptor(disallowedAuthenticator.CredentialId)],
            UserVerification = UserVerificationRequirement.Discouraged,
        });
        var email = NewUniqueEmail();
        await CreateUserAsync(factory, email,
            BuildTwoFactorProvidersJson([disallowedAuthenticator], loginChallenge: staleChallenge.ToJson()));
        var assertion = disallowedAuthenticator.MakeAssertion(staleChallenge.Challenge, _rpId, _origin,
            userHandle: null);

        // Act
        var loginContext = await factory.ContextFromPasswordWithTwoFactorAsync(email, TestPassword,
            twoFactorProviderType: ProviderKey(TwoFactorProviderType.WebAuthn),
            twoFactorToken: FakeWebAuthnAuthenticator.MakeWebClientTokenString(assertion));

        // Assert
        using var body = await AssertHelper.AssertResponseTypeIs<JsonDocument>(loginContext);
        Assert.Equal(expectToken, body.RootElement.TryGetProperty("access_token", out _));
        if (!expectToken)
        {
            var errorModel = AssertHelper.AssertJsonProperty(body.RootElement, "ErrorModel", JsonValueKind.Object);
            Assert.Equal(_invalidTwoFactorTokenMessage,
                AssertHelper.AssertJsonProperty(errorModel, "Message", JsonValueKind.String).GetString());
        }
    }

    /// <summary>
    /// When the allowlist rejects every two-step login key of a user, the recovery code still logs in.
    /// </summary>
    [Fact]
    public async Task TwoFactorLogin_WithAllowlist_OnlyDisallowedKeys_RecoveryCodeIssuesToken()
    {
        // Arrange
        const string recoveryCode = "abcdefghijklmnopqrstuvwxyz012345";
        IdentityApplicationFactory factory = _restrictedFactory;
        using var disallowedAuthenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.EdDSA);
        var email = NewUniqueEmail();
        await CreateUserAsync(factory, email, BuildTwoFactorProvidersJson(disallowedAuthenticator));
        var userRepository = factory.GetService<IUserRepository>();
        var user = await userRepository.GetByEmailAsync(email);
        Assert.NotNull(user);
        user.TwoFactorRecoveryCode = recoveryCode;
        await userRepository.ReplaceAsync(user);

        // Act
        var context = await factory.ContextFromPasswordWithTwoFactorAsync(email, TestPassword,
            twoFactorProviderType: ProviderKey(TwoFactorProviderType.RecoveryCode), twoFactorToken: recoveryCode);

        // Assert
        using var body = await AssertHelper.AssertResponseTypeIs<JsonDocument>(context);
        AssertHelper.AssertJsonProperty(body.RootElement, "access_token", JsonValueKind.String);
    }

    [Theory]
    [MemberData(nameof(TwoFactorLoginCases))]
    public async Task TwoFactorLogin_AllowedAlgorithm_IssuesToken(bool withAllowlist, COSE.Algorithm algorithm)
    {
        // Arrange
        IdentityApplicationFactory factory = withAllowlist ? _restrictedFactory : _defaultFactory;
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

    /// <summary>
    /// Registers a user, saves <paramref name="authenticator"/> as the user's passkey, and gets passkey login options.
    /// </summary>
    private static async Task<(User User, WebAuthnLoginAssertionOptionsResponseModel Options)> ArrangePasskeyLoginAsync(
        IdentityApplicationFactory factory, RegisterFinishRequestModel requestModel,
        FakeWebAuthnAuthenticator authenticator, bool supportsPrf)
    {
        // The hosts are shared, so each user needs its own email.
        requestModel.Email = NewUniqueEmail();
        requestModel.UserAsymmetricKeys = _testAccountKeys;
        var user = await factory.RegisterNewIdentityFactoryUserAsync(requestModel);
        await SeedPasskeyAsync(factory, user.Id, authenticator, supportsPrf);

        var optionsResponse = await factory.CreateClient().GetAsync("/accounts/webauthn/assertion-options");
        Assert.True(optionsResponse.IsSuccessStatusCode);
        var options = await optionsResponse.Content.ReadFromJsonAsync<WebAuthnLoginAssertionOptionsResponseModel>();
        Assert.NotNull(options);
        return (user, options);
    }

    /// <param name="supportsPrf">
    /// <c>true</c> saves the passkey with PRF decryption keys, so its PRF status is
    /// <see cref="WebAuthnPrfStatus.Enabled"/>.
    /// </param>
    private static async Task SeedPasskeyAsync(
        IdentityApplicationFactory factory, Guid userId, FakeWebAuthnAuthenticator authenticator,
        bool supportsPrf = false)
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
            SupportsPrf = supportsPrf,
            EncryptedUserKey = supportsPrf ? TestEncryptionConstants.AES256_CBC_HMAC_Encstring : null,
            EncryptedPublicKey = supportsPrf ? TestEncryptionConstants.AES256_CBC_HMAC_Encstring : null,
            EncryptedPrivateKey = supportsPrf ? TestEncryptionConstants.AES256_CBC_HMAC_Encstring : null,
        });
    }

    private static string BuildTwoFactorProvidersJson(params FakeWebAuthnAuthenticator[] authenticators) =>
        BuildTwoFactorProvidersJson(authenticators, authenticatorKey: null);

    /// <param name="authenticators">The WebAuthn two-step login keys, saved as "Key1", "Key2", and so on.</param>
    /// <param name="authenticatorKey">When set, the user also has an authenticator app with this key.</param>
    /// <param name="loginChallenge">
    /// When set, the WebAuthn metadata has this saved login challenge, as <c>WebAuthnTokenProvider.GenerateAsync</c>
    /// saves it.
    /// </param>
    private static string BuildTwoFactorProvidersJson(FakeWebAuthnAuthenticator[] authenticators,
        string? authenticatorKey = null, string? loginChallenge = null)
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

        if (loginChallenge is not null)
        {
            metaData["login"] = loginChallenge;
        }

        var providers = new Dictionary<TwoFactorProviderType, TwoFactorProvider>
        {
            [TwoFactorProviderType.WebAuthn] = new() { Enabled = true, MetaData = metaData },
        };
        if (authenticatorKey is not null)
        {
            providers[TwoFactorProviderType.Authenticator] = new()
            {
                Enabled = true,
                MetaData = new Dictionary<string, object> { ["Key"] = authenticatorKey },
            };
        }

        var user = new User();
        user.SetTwoFactorProviders(providers);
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
