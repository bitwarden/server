using System.Net;
using Bit.Api.Auth.Models.Request;
using Bit.Api.Auth.Models.Request.Accounts;
using Bit.Api.Auth.Models.Request.WebAuthn;
using Bit.Api.Auth.Models.Response.WebAuthn;
using Bit.Api.IntegrationTest.Factories;
using Bit.Api.IntegrationTest.Helpers;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models;
using Bit.Core.Auth.Repositories;
using Bit.Core.Auth.Utilities;
using Bit.Core.Platform.Push;
using Bit.Core.Repositories;
using Bit.Core.Utilities;
using Bit.Test.Common.Constants;
using Bit.Test.Common.Fakes;
using Bit.Test.Common.Helpers;
using Fido2NetLib;
using Fido2NetLib.Objects;
using Xunit;
using static Bit.Api.IntegrationTest.Auth.Helpers.TwoFactorTestHelpers;

namespace Bit.Api.IntegrationTest.Auth.WebAuthn;

/// <summary>
/// End-to-end coverage of <c>globalSettings:fido2:allowedAlgorithms</c> for passkey registration and two-factor
/// WebAuthn registration. The allowlisted host allows every algorithm except EdDSA. The default host has no
/// allowlist and shows that the current behavior does not change. No Fido2NetLib mocking:
/// <see cref="FakeWebAuthnAuthenticator"/> makes a real attestation for each algorithm.
/// </summary>
public class WebAuthnAlgorithmPolicyTests :
    IClassFixture<WebAuthnAlgorithmPolicyTests.RestrictedApiApplicationFactory>,
    IClassFixture<WebAuthnAlgorithmPolicyTests.DefaultApiApplicationFactory>,
    IAsyncLifetime
{
    private const string _rpId = "localhost";
    private const string _origin = "https://localhost:8080";

    /// <summary>
    /// Every algorithm except EdDSA, in the order of <see cref="WebAuthnCredentialAlgorithms.PreferenceOrder"/>.
    /// </summary>
    private static readonly IReadOnlyList<COSE.Algorithm> _restrictedAlgorithms =
        WebAuthnCredentialAlgorithmTestCases.AllAlgorithmsExceptEdDsa;

    private readonly RestrictedApiApplicationFactory _restrictedFactory;
    private readonly DefaultApiApplicationFactory _defaultFactory;
    private readonly HttpClient _restrictedClient;
    private readonly HttpClient _defaultClient;

    private string _restrictedEmail = null!;
    private string _defaultEmail = null!;

    /// <summary>
    /// An API host with an allowlist of every algorithm except EdDSA, set the same way as the environment variables
    /// <c>globalSettings__fido2__allowedAlgorithms__0=ES512</c>, <c>globalSettings__fido2__allowedAlgorithms__1=ES384</c>,
    /// and so on.
    /// </summary>
    public class RestrictedApiApplicationFactory : ApiApplicationFactory
    {
        public RestrictedApiApplicationFactory()
        {
            for (var i = 0; i < _restrictedAlgorithms.Count; i++)
            {
                UpdateConfiguration($"globalSettings:fido2:allowedAlgorithms:{i}", _restrictedAlgorithms[i].ToString());
            }

            SubstituteService<IPushNotificationService>(_ => { });
        }
    }

    /// <summary>
    /// An API host without an allowlist.
    /// </summary>
    public class DefaultApiApplicationFactory : ApiApplicationFactory
    {
        public DefaultApiApplicationFactory()
        {
            SubstituteService<IPushNotificationService>(_ => { });
        }
    }

    public WebAuthnAlgorithmPolicyTests(
        RestrictedApiApplicationFactory restrictedFactory,
        DefaultApiApplicationFactory defaultFactory)
    {
        _restrictedFactory = restrictedFactory;
        _defaultFactory = defaultFactory;
        _restrictedClient = restrictedFactory.CreateClient();
        _defaultClient = defaultFactory.CreateClient();
    }

    public async Task InitializeAsync()
    {
        _restrictedEmail = $"webauthn-algorithm-{Guid.NewGuid()}@bitwarden.com";
        await _restrictedFactory.LoginWithNewAccount(_restrictedEmail, MasterPasswordHash);
        await new LoginHelper(_restrictedFactory, _restrictedClient).LoginAsync(_restrictedEmail);

        _defaultEmail = $"webauthn-algorithm-{Guid.NewGuid()}@bitwarden.com";
        await _defaultFactory.LoginWithNewAccount(_defaultEmail, MasterPasswordHash);
        await new LoginHelper(_defaultFactory, _defaultClient).LoginAsync(_defaultEmail);
    }

    public Task DisposeAsync()
    {
        _restrictedClient.Dispose();
        _defaultClient.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public void Startup_UnknownAlgorithmName_Fails()
    {
        using var factory = new ApiApplicationFactory();
        factory.UpdateConfiguration("globalSettings:fido2:allowedAlgorithms:0", "Ed25519");

        var exception = Record.Exception(() => factory.CreateClient());

        Assert.NotNull(exception);
        Assert.Contains(Flatten(exception), e =>
            e is InvalidOperationException && e.Message.Contains("globalSettings:fido2:allowedAlgorithms"));
    }

    [Fact]
    public void Startup_NonIndexedAllowedAlgorithms_Fails()
    {
        // The same as the environment variable globalSettings__fido2__allowedAlgorithms=ES256,RS256.
        using var factory = new ApiApplicationFactory();
        factory.UpdateConfiguration("globalSettings:fido2:allowedAlgorithms", "ES256,RS256");

        var exception = Record.Exception(() => factory.CreateClient());

        Assert.NotNull(exception);
        Assert.Contains(Flatten(exception), e =>
            e is InvalidOperationException && e.Message.Contains("fido2:allowedAlgorithms is malformed: the values are not indexed"));
    }

    [Fact]
    public async Task PasskeyRegistrationOptions_WithAllowlist_AdvertiseOnlyAllowedAlgorithms()
    {
        var options = await PostPasskeyAttestationOptionsAsync(_restrictedClient);

        Assert.Equal(_restrictedAlgorithms, options.Options.PubKeyCredParams.Select(p => p.Alg));
    }

    [Fact]
    public async Task PasskeyRegistrationOptions_WithoutAllowlist_AdvertisePreferenceOrder()
    {
        var options = await PostPasskeyAttestationOptionsAsync(_defaultClient);

        Assert.Equal(WebAuthnCredentialAlgorithms.PreferenceOrder.Select(p => p.Alg),
            options.Options.PubKeyCredParams.Select(p => p.Alg));
    }

    [Theory]
    [MemberData(nameof(WebAuthnCredentialAlgorithmTestCases.AcceptedAlgorithmsExceptEdDsa),
        MemberType = typeof(WebAuthnCredentialAlgorithmTestCases))]
    public async Task PasskeyRegistration_WithAllowlist_AllowedAlgorithm_CreatesCredential(COSE.Algorithm algorithm)
    {
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: algorithm);

        var response = await RegisterPasskeyAsync(_restrictedClient, authenticator);

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var passkey = Assert.Single(await GetPasskeysAsync(_restrictedFactory, _restrictedEmail));
        Assert.Equal(CoreHelpers.Base64UrlEncode(authenticator.GetCosePublicKey()), passkey.PublicKey);
    }

    [Fact]
    public async Task PasskeyRegistration_WithAllowlist_EdDsa_IsRejected()
    {
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.EdDSA);

        var response = await RegisterPasskeyAsync(_restrictedClient, authenticator);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(WebAuthnRegistrationErrorMessages.AlgorithmNotAllowed, await response.Content.ReadAsStringAsync());
        Assert.Empty(await GetPasskeysAsync(_restrictedFactory, _restrictedEmail));
    }

    /// <summary>
    /// Control for <see cref="PasskeyRegistration_WithAllowlist_EdDsa_IsRejected"/>: the same EdDSA attestation passes
    /// on a host without an allowlist, so the allowlist alone causes the rejection.
    /// </summary>
    [Fact]
    public async Task PasskeyRegistration_WithoutAllowlist_EdDsa_CreatesCredential()
    {
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.EdDSA);

        var response = await RegisterPasskeyAsync(_defaultClient, authenticator);

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        Assert.Single(await GetPasskeysAsync(_defaultFactory, _defaultEmail));
    }

    /// <summary>
    /// A PRF passkey puts a <c>credProtect</c> and <c>hmac-secret</c> extension map after the credential public key.
    /// With the allowlist, the server reads the key algorithm, accepts the registration, and saves the PRF keys.
    /// </summary>
    [Fact]
    public async Task PasskeyRegistration_WithAllowlist_PrfExtensionData_CreatesPrfCredential()
    {
        using var authenticator = new FakeWebAuthnAuthenticator();

        var response = await RegisterPrfPasskeyAsync(_restrictedClient, authenticator);

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var passkey = Assert.Single(await GetPasskeysAsync(_restrictedFactory, _restrictedEmail));
        Assert.Equal(CoreHelpers.Base64UrlEncode(authenticator.GetCosePublicKey()), passkey.PublicKey);
        Assert.Equal(WebAuthnPrfStatus.Enabled, passkey.GetPrfStatus());
    }

    [Fact]
    public async Task PasskeyRegistration_WithAllowlist_PrfExtensionData_EdDsa_IsRejected()
    {
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.EdDSA);

        var response = await RegisterPrfPasskeyAsync(_restrictedClient, authenticator);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(WebAuthnRegistrationErrorMessages.AlgorithmNotAllowed, await response.Content.ReadAsStringAsync());
        Assert.Empty(await GetPasskeysAsync(_restrictedFactory, _restrictedEmail));
    }

    /// <summary>
    /// An authenticator that supports EdDSA and ES256 selects the first of them that the server offers. Without an
    /// allowlist, EdDSA comes before ES256 in the preference order. With the allowlist, the server does not
    /// offer EdDSA, so the same authenticator selects ES256 and the registration succeeds. The server saves the public key
    /// of the selected algorithm.
    /// </summary>
    [Theory]
    [InlineData(true, COSE.Algorithm.ES256)]
    [InlineData(false, COSE.Algorithm.EdDSA)]
    public async Task PasskeyRegistration_AuthenticatorSupportsEdDsaAndEs256_SelectsFirstOfferedAlgorithm(
        bool withAllowlist, COSE.Algorithm expectedAlgorithm)
    {
        var client = withAllowlist ? _restrictedClient : _defaultClient;
        ApiApplicationFactory factory = withAllowlist ? _restrictedFactory : _defaultFactory;
        var email = withAllowlist ? _restrictedEmail : _defaultEmail;
        var options = await PostPasskeyAttestationOptionsAsync(client);
        using var authenticator = FakeWebAuthnAuthenticator.ForRegistration(
            options.Options.PubKeyCredParams, COSE.Algorithm.EdDSA, COSE.Algorithm.ES256);

        var response = await client.PostAsJsonAsync("/webauthn", new WebAuthnLoginCredentialCreateRequestModel
        {
            DeviceResponse = authenticator.MakeAttestation(options.Options.Challenge, _rpId, _origin),
            Name = "Test Passkey",
            Token = options.Token,
            SupportsPrf = false,
        });

        Assert.Equal(expectedAlgorithm, authenticator.Algorithm);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var passkey = Assert.Single(await GetPasskeysAsync(factory, email));
        Assert.Equal(CoreHelpers.Base64UrlEncode(authenticator.GetCosePublicKey()), passkey.PublicKey);
    }

    /// <summary>
    /// The two-step login version of
    /// <see cref="PasskeyRegistration_AuthenticatorSupportsEdDsaAndEs256_SelectsFirstOfferedAlgorithm"/>.
    /// </summary>
    [Theory]
    [InlineData(true, COSE.Algorithm.ES256)]
    [InlineData(false, COSE.Algorithm.EdDSA)]
    public async Task TwoFactorRegistration_AuthenticatorSupportsEdDsaAndEs256_SelectsFirstOfferedAlgorithm(
        bool withAllowlist, COSE.Algorithm expectedAlgorithm)
    {
        var client = withAllowlist ? _restrictedClient : _defaultClient;
        ApiApplicationFactory factory = withAllowlist ? _restrictedFactory : _defaultFactory;
        var email = withAllowlist ? _restrictedEmail : _defaultEmail;
        var (userVerificationToken, options) = await StartTwoFactorRegistrationAsync(client);
        using var authenticator = FakeWebAuthnAuthenticator.ForRegistration(
            options.PubKeyCredParams, COSE.Algorithm.EdDSA, COSE.Algorithm.ES256);

        var response = await client.PutAsJsonAsync("/two-factor/webauthn", new TwoFactorWebAuthnUpdateRequestModel
        {
            Id = 1,
            Name = "Test Key",
            DeviceResponse = authenticator.MakeAttestation(options.Challenge, _rpId, _origin),
            UserVerificationToken = userVerificationToken,
        });

        Assert.Equal(expectedAlgorithm, authenticator.Algorithm);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var key = await GetTwoFactorKeyAsync(factory, email);
        Assert.NotNull(key);
        Assert.Equal(authenticator.GetCosePublicKey(), key.PublicKey);
    }

    [Fact]
    public async Task TwoFactorRegistrationOptions_WithAllowlist_AdvertiseOnlyAllowedAlgorithms()
    {
        var (_, options) = await StartTwoFactorRegistrationAsync(_restrictedClient);

        Assert.Equal(_restrictedAlgorithms, options.PubKeyCredParams.Select(p => p.Alg));
    }

    [Theory]
    [MemberData(nameof(WebAuthnCredentialAlgorithmTestCases.AcceptedAlgorithmsExceptEdDsa),
        MemberType = typeof(WebAuthnCredentialAlgorithmTestCases))]
    public async Task TwoFactorRegistration_WithAllowlist_AllowedAlgorithm_SavesKey(COSE.Algorithm algorithm)
    {
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: algorithm);

        var response = await RegisterTwoFactorKeyAsync(_restrictedClient, authenticator);

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var key = await GetTwoFactorKeyAsync(_restrictedFactory, _restrictedEmail);
        Assert.NotNull(key);
        Assert.Equal(authenticator.GetCosePublicKey(), key.PublicKey);
    }

    [Fact]
    public async Task TwoFactorRegistration_WithAllowlist_EdDsa_IsRejected()
    {
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.EdDSA);

        var response = await RegisterTwoFactorKeyAsync(_restrictedClient, authenticator);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(WebAuthnRegistrationErrorMessages.AlgorithmNotAllowed, await response.Content.ReadAsStringAsync());
        Assert.False(await HasTwoFactorKeyAsync(_restrictedFactory, _restrictedEmail));
    }

    /// <summary>
    /// Control for <see cref="TwoFactorRegistration_WithAllowlist_EdDsa_IsRejected"/>.
    /// </summary>
    [Fact]
    public async Task TwoFactorRegistration_WithoutAllowlist_EdDsa_SavesKey()
    {
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.EdDSA);

        var response = await RegisterTwoFactorKeyAsync(_defaultClient, authenticator);

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        Assert.True(await HasTwoFactorKeyAsync(_defaultFactory, _defaultEmail));
    }

    /// <summary>
    /// A user whose only two-step login key has a disallowed algorithm can register an allowed key and then delete
    /// the disallowed key. The server does not delete the last key, so the user registers the new key first.
    /// </summary>
    [Fact]
    public async Task TwoFactorKeys_WithAllowlist_DisallowedKey_CanBeReplacedAndDeleted()
    {
        // Arrange
        using var disallowedAuthenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.EdDSA);
        await SeedTwoFactorKeyAsync(_restrictedFactory, _restrictedEmail, disallowedAuthenticator);
        using var allowedAuthenticator = new FakeWebAuthnAuthenticator();

        // Act
        var registerResponse = await RegisterTwoFactorKeyAsync(_restrictedClient, allowedAuthenticator, id: 2);
        var userVerificationToken = await GetTwoFactorUserVerificationTokenAsync(_restrictedClient);
        var deleteResponse = await SendJsonAsync(_restrictedClient, HttpMethod.Delete, "/two-factor/webauthn",
            new TwoFactorWebAuthnDeleteRequestModel { Id = 1, UserVerificationToken = userVerificationToken });

        // Assert
        Assert.True(registerResponse.IsSuccessStatusCode, await registerResponse.Content.ReadAsStringAsync());
        Assert.True(deleteResponse.IsSuccessStatusCode, await deleteResponse.Content.ReadAsStringAsync());
        var user = await _restrictedFactory.GetService<IUserRepository>().GetByEmailAsync(_restrictedEmail);
        Assert.NotNull(user);
        var provider = user.GetTwoFactorProvider(TwoFactorProviderType.WebAuthn);
        Assert.NotNull(provider);
        Assert.True(provider.Enabled);
        var key = Assert.Single(provider.MetaData, k => k.Key.StartsWith("Key"));
        Assert.Equal("Key2", key.Key);
        Assert.Equal(allowedAuthenticator.GetCosePublicKey(),
            new TwoFactorProvider.WebAuthnData((dynamic)key.Value).PublicKey);
    }

    private static async Task<WebAuthnCredentialCreateOptionsResponseModel> PostPasskeyAttestationOptionsAsync(
        HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/webauthn/attestation-options",
            new SecretVerificationRequestModel { MasterPasswordHash = MasterPasswordHash });
        response.EnsureSuccessStatusCode();
        var options = await response.Content.ReadFromJsonAsync<WebAuthnCredentialCreateOptionsResponseModel>();
        Assert.NotNull(options);
        return options;
    }

    private static async Task<HttpResponseMessage> RegisterPasskeyAsync(
        HttpClient client, FakeWebAuthnAuthenticator authenticator)
    {
        var options = await PostPasskeyAttestationOptionsAsync(client);
        var attestation = authenticator.MakeAttestation(options.Options.Challenge, _rpId, _origin);
        return await client.PostAsJsonAsync("/webauthn", new WebAuthnLoginCredentialCreateRequestModel
        {
            DeviceResponse = attestation,
            Name = "Test Passkey",
            Token = options.Token,
            SupportsPrf = false,
        });
    }

    /// <summary>
    /// Registers a PRF passkey: the attestation has PRF extension data and the request has the PRF keys.
    /// </summary>
    private static async Task<HttpResponseMessage> RegisterPrfPasskeyAsync(
        HttpClient client, FakeWebAuthnAuthenticator authenticator)
    {
        var options = await PostPasskeyAttestationOptionsAsync(client);
        var attestation = authenticator.MakeAttestation(options.Options.Challenge, _rpId, _origin,
            withPrfExtension: true);
        return await client.PostAsJsonAsync("/webauthn", new WebAuthnLoginCredentialCreateRequestModel
        {
            DeviceResponse = attestation,
            Name = "Test PRF Passkey",
            Token = options.Token,
            SupportsPrf = true,
            EncryptedUserKey = TestEncryptionConstants.RSA2048_OAEPSHA1_B64_Encstring,
            EncryptedPublicKey = TestEncryptionConstants.AES256_CBC_HMAC_Encstring,
            EncryptedPrivateKey = TestEncryptionConstants.AES256_CBC_HMAC_Encstring,
        });
    }

    private static async Task<string> GetTwoFactorUserVerificationTokenAsync(HttpClient client)
    {
        var getResponse = await client.PostAsJsonAsync("/two-factor/get-webauthn",
            new { MasterPasswordHash = MasterPasswordHash });
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
        return (await ReadJsonRootAsync(getResponse)).GetProperty("userVerificationToken").GetString()!;
    }

    private static async Task<(string UserVerificationToken, CredentialCreateOptions Options)>
        StartTwoFactorRegistrationAsync(HttpClient client)
    {
        var userVerificationToken = await GetTwoFactorUserVerificationTokenAsync(client);

        var challengeResponse = await client.PostAsJsonAsync("/two-factor/get-webauthn-challenge",
            new TwoFactorWebAuthnChallengeRequestModel { UserVerificationToken = userVerificationToken });
        Assert.Equal(HttpStatusCode.OK, challengeResponse.StatusCode);
        var options = CredentialCreateOptions.FromJson(
            (await ReadJsonRootAsync(challengeResponse)).GetProperty("options").GetRawText());

        return (userVerificationToken, options);
    }

    private static async Task<HttpResponseMessage> RegisterTwoFactorKeyAsync(
        HttpClient client, FakeWebAuthnAuthenticator authenticator, int id = 1)
    {
        var (userVerificationToken, options) = await StartTwoFactorRegistrationAsync(client);
        var attestation = authenticator.MakeAttestation(options.Challenge, _rpId, _origin);
        return await client.PutAsJsonAsync("/two-factor/webauthn", new TwoFactorWebAuthnUpdateRequestModel
        {
            Id = id,
            Name = "Test Key",
            DeviceResponse = attestation,
            UserVerificationToken = userVerificationToken,
        });
    }

    private static async Task<ICollection<Core.Auth.Entities.WebAuthnCredential>> GetPasskeysAsync(
        ApiApplicationFactory factory, string email)
    {
        var user = await factory.GetService<IUserRepository>().GetByEmailAsync(email);
        Assert.NotNull(user);
        return await factory.GetService<IWebAuthnCredentialRepository>().GetManyByUserIdAsync(user.Id);
    }

    /// <summary>
    /// Saves <paramref name="authenticator"/> as the user's only two-step login key ("Key1"), as a registration before
    /// the allowlist saved it.
    /// </summary>
    private static async Task SeedTwoFactorKeyAsync(
        ApiApplicationFactory factory, string email, FakeWebAuthnAuthenticator authenticator)
    {
        var userRepository = factory.GetService<IUserRepository>();
        var user = await userRepository.GetByEmailAsync(email);
        Assert.NotNull(user);
        user.SetTwoFactorProviders(new Dictionary<TwoFactorProviderType, TwoFactorProvider>
        {
            [TwoFactorProviderType.WebAuthn] = new()
            {
                Enabled = true,
                MetaData = new Dictionary<string, object>
                {
                    ["Key1"] = new TwoFactorProvider.WebAuthnData
                    {
                        Name = "Disallowed Key",
                        Descriptor = new PublicKeyCredentialDescriptor(authenticator.CredentialId),
                        PublicKey = authenticator.GetCosePublicKey(),
                        UserHandle = user.Id.ToByteArray(),
                        SignatureCounter = 0,
                        CredType = "none",
                        RegDate = DateTime.UtcNow,
                        AaGuid = Guid.Empty,
                    },
                },
            },
        });
        await userRepository.ReplaceAsync(user);
    }

    private static async Task<bool> HasTwoFactorKeyAsync(ApiApplicationFactory factory, string email)
    {
        var user = await factory.GetService<IUserRepository>().GetByEmailAsync(email);
        Assert.NotNull(user);
        var provider = user.GetTwoFactorProvider(TwoFactorProviderType.WebAuthn);
        return provider?.MetaData?.ContainsKey("Key1") == true;
    }

    private static async Task<TwoFactorProvider.WebAuthnData?> GetTwoFactorKeyAsync(
        ApiApplicationFactory factory, string email)
    {
        var user = await factory.GetService<IUserRepository>().GetByEmailAsync(email);
        Assert.NotNull(user);
        var provider = user.GetTwoFactorProvider(TwoFactorProviderType.WebAuthn);
        if (provider?.MetaData is null || !provider.MetaData.TryGetValue("Key1", out var keyData))
        {
            return null;
        }

        return new TwoFactorProvider.WebAuthnData((dynamic)keyData);
    }

    private static IEnumerable<Exception> Flatten(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            yield return current;
            if (current is AggregateException aggregate)
            {
                foreach (var inner in aggregate.InnerExceptions.SelectMany(Flatten))
                {
                    yield return inner;
                }
            }
        }
    }
}
