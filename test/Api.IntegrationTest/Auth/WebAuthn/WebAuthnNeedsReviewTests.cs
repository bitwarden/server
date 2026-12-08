using System.Net;
using System.Text.Json;
using Bit.Api.Auth.Models.Request;
using Bit.Api.Auth.Models.Request.Accounts;
using Bit.Api.Auth.Models.Request.WebAuthn;
using Bit.Api.Auth.Models.Response.WebAuthn;
using Bit.Api.IntegrationTest.Factories;
using Bit.Api.IntegrationTest.Helpers;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models;
using Bit.Core.Auth.Services;
using Bit.Core.Platform.Push;
using Bit.Core.Repositories;
using Bit.Core.Settings;
using Bit.Test.Common.Fakes;
using Fido2NetLib;
using Fido2NetLib.Objects;
using Xunit;
using static Bit.Api.IntegrationTest.Auth.Helpers.TwoFactorTestHelpers;

namespace Bit.Api.IntegrationTest.Auth.WebAuthn;

/// <summary>
/// Lists login passkeys and two-step login passkeys while the server configuration lists RS256 as an algorithm whose
/// credentials need review. Each test builds its own factory, because the algorithms are read from configuration when
/// the factory starts.
/// </summary>
public class WebAuthnNeedsReviewTests
{
    private const string _rpId = "localhost";
    private const string _origin = "https://localhost:8080";
    private const string _weakAlgorithmsKey = "globalSettings:webAuthn:weakAlgorithms";

    private static readonly string[] _weakAlgorithms = ["RS256"];

    [Fact]
    public async Task LoginPasskeys_AlgorithmListed_NeedsReview()
    {
        await using var factory = CreateFactory(_weakAlgorithms);
        var client = await LoginWithNewAccountAsync(factory);

        var listedResponse = await RegisterLoginPasskeyAsync(client, COSE.Algorithm.RS256);
        var notListedResponse = await RegisterLoginPasskeyAsync(client, COSE.Algorithm.ES384);

        AssertCredential(listedResponse, COSE.Algorithm.RS256, needsReview: true);
        AssertCredential(notListedResponse, COSE.Algorithm.ES384, needsReview: false);

        var listResponse = await client.GetAsync("/webauthn");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        var listed = (await ReadJsonRootAsync(listResponse)).GetProperty("data").EnumerateArray().ToList();
        Assert.Equal(2, listed.Count);
        AssertCredential(Assert.Single(listed, c => c.GetProperty("id").GetString() == Id(listedResponse)),
            COSE.Algorithm.RS256, needsReview: true);
        AssertCredential(Assert.Single(listed, c => c.GetProperty("id").GetString() == Id(notListedResponse)),
            COSE.Algorithm.ES384, needsReview: false);
    }

    [Fact]
    public async Task TwoFactorPasskeys_AlgorithmListed_NeedsReview()
    {
        await using var factory = CreateFactory(_weakAlgorithms);
        var client = await LoginWithNewAccountAsync(factory);
        var userVerificationToken = await GetTwoFactorUserVerificationTokenAsync(client);

        await RegisterTwoFactorPasskeyAsync(client, userVerificationToken, 1, COSE.Algorithm.ES384);
        var updateResponse =
            await RegisterTwoFactorPasskeyAsync(client, userVerificationToken, 2, COSE.Algorithm.RS256);

        AssertTwoFactorKeys(updateResponse);

        var getResponse = await client.PostAsJsonAsync("/two-factor/get-webauthn",
            new SecretVerificationRequestModel { MasterPasswordHash = MasterPasswordHash });
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
        AssertTwoFactorKeys(await ReadJsonRootAsync(getResponse));

        Assert.True(await GetWebAuthnKeysNeedReviewAsync(client));
    }

    [Fact]
    public async Task TwoFactorProviders_NoPasskeyOfListedAlgorithm_WebAuthnFalseAndOtherProvidersNull()
    {
        await using var factory = CreateFactory(_weakAlgorithms);
        var client = await LoginWithNewAccountAsync(factory);
        var userVerificationToken = await GetTwoFactorUserVerificationTokenAsync(client);
        await RegisterTwoFactorPasskeyAsync(client, userVerificationToken, 1, COSE.Algorithm.ES384);
        await EnableEmailProviderAsync(factory, client);

        var response = await client.GetAsync("/two-factor");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var providers = (await ReadJsonRootAsync(response)).GetProperty("data").EnumerateArray().ToList();
        var webAuthn = Assert.Single(providers,
            p => p.GetProperty("type").GetInt32() == (int)TwoFactorProviderType.WebAuthn);
        Assert.False(webAuthn.GetProperty("webAuthnKeysNeedReview").GetBoolean());
        var email = Assert.Single(providers,
            p => p.GetProperty("type").GetInt32() == (int)TwoFactorProviderType.Email);
        Assert.Equal(JsonValueKind.Null, email.GetProperty("webAuthnKeysNeedReview").ValueKind);
    }

    /// <summary>
    /// An entry that is not an algorithm name stops the server when it starts.
    /// </summary>
    [Fact]
    public async Task Startup_EntryNotAnAlgorithmName_Fails()
    {
        await using var factory = CreateFactory(["RS256", "RS265"]);

        var exception = Record.Exception(() => factory.CreateClient());

        var argumentException = Assert.IsType<ArgumentException>(exception?.GetBaseException());
        Assert.Contains("'RS265'", argumentException.Message);
    }

    private static ApiApplicationFactory CreateFactory(IReadOnlyList<string> weakAlgorithms)
    {
        var factory = new ApiApplicationFactory();
        factory.SubstituteService<IPushNotificationService>(_ => { });
        factory.SubstituteService<ITwoFactorEmailService>(_ => { });
        for (var i = 0; i < weakAlgorithms.Count; i++)
        {
            factory.UpdateConfiguration($"{_weakAlgorithmsKey}:{i}", weakAlgorithms[i]);
        }

        return factory;
    }

    private static async Task<HttpClient> LoginWithNewAccountAsync(ApiApplicationFactory factory)
    {
        var email = $"webauthn-review-{Guid.NewGuid()}@bitwarden.com";
        await factory.LoginWithNewAccount(email, MasterPasswordHash);
        var client = factory.CreateClient();
        await new LoginHelper(factory, client).LoginAsync(email);

        // The factory must have read the setting, or the tests that expect no review would pass for the wrong reason.
        Assert.Equal([COSE.Algorithm.RS256], factory.GetService<GlobalSettings>().WebAuthn.WeakCoseAlgorithms);
        return client;
    }

    private static async Task<JsonElement> RegisterLoginPasskeyAsync(HttpClient client, COSE.Algorithm algorithm)
    {
        var optionsResponse = await client.PostAsJsonAsync("/webauthn/attestation-options",
            new SecretVerificationRequestModel { MasterPasswordHash = MasterPasswordHash });
        Assert.Equal(HttpStatusCode.OK, optionsResponse.StatusCode);
        var options =
            (await optionsResponse.Content.ReadFromJsonAsync<WebAuthnCredentialCreateOptionsResponseModel>())!;
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: algorithm);
        var attestation = authenticator.MakeAttestation(options.Options.Challenge, _rpId, _origin);

        var response = await client.PostAsJsonAsync("/webauthn", new WebAuthnLoginCredentialCreateRequestModel
        {
            DeviceResponse = attestation,
            Name = $"{algorithm} passkey",
            Token = options.Token,
            SupportsPrf = false,
        });

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await ReadJsonRootAsync(response);
    }

    private static async Task<string> GetTwoFactorUserVerificationTokenAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/two-factor/get-webauthn",
            new SecretVerificationRequestModel { MasterPasswordHash = MasterPasswordHash });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var (_, userVerificationToken) = await ReadEnabledAndUserVerificationTokenAsync(response, "webAuthn");
        Assert.False(string.IsNullOrEmpty(userVerificationToken));
        return userVerificationToken;
    }

    private static async Task<JsonElement> RegisterTwoFactorPasskeyAsync(HttpClient client,
        string userVerificationToken, int id, COSE.Algorithm algorithm)
    {
        var challengeResponse = await client.PostAsJsonAsync("/two-factor/get-webauthn-challenge",
            new TwoFactorWebAuthnChallengeRequestModel { UserVerificationToken = userVerificationToken });
        Assert.Equal(HttpStatusCode.OK, challengeResponse.StatusCode);
        var options = CredentialCreateOptions.FromJson(
            (await ReadJsonRootAsync(challengeResponse)).GetProperty("options").GetRawText());
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: algorithm);
        var attestation = authenticator.MakeAttestation(options.Challenge, _rpId, _origin);

        var response = await client.PutAsJsonAsync("/two-factor/webauthn", new TwoFactorWebAuthnUpdateRequestModel
        {
            Id = id,
            Name = $"{algorithm} passkey",
            DeviceResponse = attestation,
            UserVerificationToken = userVerificationToken,
        });

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return await ReadJsonRootAsync(response);
    }

    /// <summary>
    /// Adds an enabled email provider next to the user's two-step login passkeys.
    /// </summary>
    private static async Task EnableEmailProviderAsync(ApiApplicationFactory factory, HttpClient client)
    {
        var profileResponse = await client.GetAsync("/accounts/profile");
        Assert.Equal(HttpStatusCode.OK, profileResponse.StatusCode);
        var userId = Guid.Parse((await ReadJsonRootAsync(profileResponse)).GetProperty("id").GetString()!);
        var userRepository = factory.GetService<IUserRepository>();
        var user = (await userRepository.GetByIdAsync(userId))!;
        var providers = user.GetTwoFactorProviders()!;
        providers[TwoFactorProviderType.Email] = new TwoFactorProvider
        {
            Enabled = true,
            MetaData = new Dictionary<string, object> { ["Email"] = user.Email },
        };
        user.SetTwoFactorProviders(providers);
        await userRepository.ReplaceAsync(user);
    }

    private static async Task<bool> GetWebAuthnKeysNeedReviewAsync(HttpClient client)
    {
        var response = await client.GetAsync("/two-factor");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var webAuthn = Assert.Single((await ReadJsonRootAsync(response)).GetProperty("data").EnumerateArray(),
            p => p.GetProperty("type").GetInt32() == (int)TwoFactorProviderType.WebAuthn);
        return webAuthn.GetProperty("webAuthnKeysNeedReview").GetBoolean();
    }

    private static void AssertTwoFactorKeys(JsonElement root)
    {
        var keys = root.GetProperty("webAuthn").GetProperty("keys").EnumerateArray().ToList();
        Assert.Equal(2, keys.Count);
        AssertCredential(Assert.Single(keys, k => k.GetProperty("id").GetInt32() == 1),
            COSE.Algorithm.ES384, needsReview: false);
        AssertCredential(Assert.Single(keys, k => k.GetProperty("id").GetInt32() == 2),
            COSE.Algorithm.RS256, needsReview: true);
    }

    private static void AssertCredential(JsonElement credential, COSE.Algorithm algorithm, bool needsReview)
    {
        Assert.Equal((int)algorithm, credential.GetProperty("algorithm").GetInt32());
        Assert.Equal(needsReview, credential.GetProperty("needsReview").GetBoolean());
    }

    private static string? Id(JsonElement credential) => credential.GetProperty("id").GetString();
}
