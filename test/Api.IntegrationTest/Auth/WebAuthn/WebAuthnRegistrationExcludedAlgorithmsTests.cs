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
using Bit.Core.Auth.Services;
using Bit.Core.Auth.Utilities;
using Bit.Core.Platform.Push;
using Bit.Core.Repositories;
using Bit.Core.Settings;
using Bit.Core.Utilities;
using Bit.Test.Common.Fakes;
using Fido2NetLib;
using Fido2NetLib.Objects;
using Xunit;
using static Bit.Api.IntegrationTest.Auth.Helpers.TwoFactorTestHelpers;

namespace Bit.Api.IntegrationTest.Auth.WebAuthn;

/// <summary>
/// Registers log in with passkey credentials and two-step login keys while the server configuration excludes key
/// algorithms from registration. Each test builds its own factory, because the excluded algorithms are read from
/// configuration when the factory starts.
/// </summary>
public class WebAuthnRegistrationExcludedAlgorithmsTests
{
    private const string _rpId = "localhost";
    private const string _origin = "https://localhost:8080";
    private const string _excludedAlgorithmsKey = "globalSettings:webAuthn:excludedRegistrationAlgorithms";

    private static readonly string[] _excludedAlgorithms = ["ES384", "EdDSA"];

    /// <summary>
    /// An authenticator that supports both excluded algorithms and ES256 creates an ES256 key.
    /// </summary>
    private static readonly COSE.Algorithm[] _authenticatorAlgorithms =
        [COSE.Algorithm.ES384, COSE.Algorithm.EdDSA, COSE.Algorithm.ES256];

    private static IEnumerable<COSE.Algorithm> ExpectedOfferedAlgorithms =>
        WebAuthnCredentialAlgorithms.PreferenceOrder
            .Select(p => p.Alg)
            .Where(a => a is not (COSE.Algorithm.ES384 or COSE.Algorithm.EdDSA));

    [Fact]
    public async Task PasskeyRegistration_ExcludedAlgorithms_RegistersWithNextPreferredAlgorithm()
    {
        await using var factory = CreateFactory(_excludedAlgorithms);
        var (client, email) = await LoginWithNewAccountAsync(factory);

        var optionsResponse = await PostAttestationOptionsAsync(client);
        Assert.Equal(HttpStatusCode.OK, optionsResponse.StatusCode);
        var options = (await optionsResponse.Content.ReadFromJsonAsync<WebAuthnCredentialCreateOptionsResponseModel>())!;
        Assert.Equal(ExpectedOfferedAlgorithms, options.Options.PubKeyCredParams.Select(p => p.Alg));
        Assert.True(options.HasExcludedAlgorithms);

        using var authenticator = FakeWebAuthnAuthenticator.ForRegistration(
            options.Options.PubKeyCredParams, _authenticatorAlgorithms);
        Assert.Equal(COSE.Algorithm.ES256, authenticator.Algorithm);
        var attestation = authenticator.MakeAttestation(options.Options.Challenge, _rpId, _origin);

        var response = await client.PostAsJsonAsync("/webauthn", new WebAuthnLoginCredentialCreateRequestModel
        {
            DeviceResponse = attestation,
            Name = "Passkey",
            Token = options.Token,
            SupportsPrf = false,
        });

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var user = await factory.GetService<IUserRepository>().GetByEmailAsync(email);
        var credential = Assert.Single(
            await factory.GetService<IWebAuthnCredentialRepository>().GetManyByUserIdAsync(user!.Id));
        Assert.Equal(CoreHelpers.Base64UrlEncode(authenticator.GetCosePublicKey()), credential.PublicKey);
    }

    [Fact]
    public async Task TwoFactorRegistration_ExcludedAlgorithms_RegistersWithNextPreferredAlgorithm()
    {
        await using var factory = CreateFactory(_excludedAlgorithms);
        var (client, email) = await LoginWithNewAccountAsync(factory);
        var userVerificationToken = await GetTwoFactorUserVerificationTokenAsync(client);

        var challengeResponse = await PostTwoFactorChallengeAsync(client, userVerificationToken);
        Assert.Equal(HttpStatusCode.OK, challengeResponse.StatusCode);
        var root = await ReadJsonRootAsync(challengeResponse);
        var options = CredentialCreateOptions.FromJson(root.GetProperty("options").GetRawText());
        Assert.Equal(ExpectedOfferedAlgorithms, options.PubKeyCredParams.Select(p => p.Alg));
        Assert.True(root.GetProperty("hasExcludedAlgorithms").GetBoolean());

        using var authenticator = FakeWebAuthnAuthenticator.ForRegistration(
            options.PubKeyCredParams, _authenticatorAlgorithms);
        Assert.Equal(COSE.Algorithm.ES256, authenticator.Algorithm);
        var attestation = authenticator.MakeAttestation(options.Challenge, _rpId, _origin);

        var response = await client.PutAsJsonAsync("/two-factor/webauthn", new TwoFactorWebAuthnUpdateRequestModel
        {
            Id = 1,
            Name = "Security key",
            DeviceResponse = attestation,
            UserVerificationToken = userVerificationToken,
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var user = await factory.GetService<IUserRepository>().GetByEmailAsync(email);
        var provider = user!.GetTwoFactorProvider(TwoFactorProviderType.WebAuthn);
        Assert.NotNull(provider);
        var key = new TwoFactorProvider.WebAuthnData((dynamic)provider.MetaData["Key1"]);
        Assert.Equal(authenticator.GetCosePublicKey(), key.PublicKey);
    }

    /// <summary>
    /// The server stores the offered algorithms when registration starts. An algorithm excluded after that is
    /// still rejected when the registration completes.
    /// </summary>
    [Fact]
    public async Task PasskeyRegistration_AlgorithmExcludedAfterRegistrationStarted_ReturnsBadRequest()
    {
        await using var factory = CreateFactory([]);
        var (client, email) = await LoginWithNewAccountAsync(factory);
        var optionsResponse = await PostAttestationOptionsAsync(client);
        Assert.Equal(HttpStatusCode.OK, optionsResponse.StatusCode);
        var options = (await optionsResponse.Content.ReadFromJsonAsync<WebAuthnCredentialCreateOptionsResponseModel>())!;
        Assert.Contains(options.Options.PubKeyCredParams, p => p.Alg == COSE.Algorithm.ES256);
        Assert.False(options.HasExcludedAlgorithms);
        using var authenticator = FakeWebAuthnAuthenticator.ForRegistration(
            options.Options.PubKeyCredParams, [COSE.Algorithm.ES256]);
        var attestation = authenticator.MakeAttestation(options.Options.Challenge, _rpId, _origin);

        factory.GetService<GlobalSettings>().WebAuthn.ExcludedRegistrationAlgorithms = ["ES256"];
        var response = await client.PostAsJsonAsync("/webauthn", new WebAuthnLoginCredentialCreateRequestModel
        {
            DeviceResponse = attestation,
            Name = "Passkey",
            Token = options.Token,
            SupportsPrf = false,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var user = await factory.GetService<IUserRepository>().GetByEmailAsync(email);
        Assert.Empty(await factory.GetService<IWebAuthnCredentialRepository>().GetManyByUserIdAsync(user!.Id));
    }

    /// <summary>
    /// The server stores the offered algorithms when registration starts. An algorithm excluded after that is
    /// still rejected when the registration completes.
    /// </summary>
    [Fact]
    public async Task TwoFactorRegistration_AlgorithmExcludedAfterRegistrationStarted_ReturnsBadRequest()
    {
        await using var factory = CreateFactory([]);
        var (client, email) = await LoginWithNewAccountAsync(factory);
        var userVerificationToken = await GetTwoFactorUserVerificationTokenAsync(client);
        var challengeResponse = await PostTwoFactorChallengeAsync(client, userVerificationToken);
        Assert.Equal(HttpStatusCode.OK, challengeResponse.StatusCode);
        var root = await ReadJsonRootAsync(challengeResponse);
        var options = CredentialCreateOptions.FromJson(root.GetProperty("options").GetRawText());
        Assert.Contains(options.PubKeyCredParams, p => p.Alg == COSE.Algorithm.ES256);
        Assert.False(root.GetProperty("hasExcludedAlgorithms").GetBoolean());
        using var authenticator = FakeWebAuthnAuthenticator.ForRegistration(
            options.PubKeyCredParams, [COSE.Algorithm.ES256]);
        var attestation = authenticator.MakeAttestation(options.Challenge, _rpId, _origin);

        factory.GetService<GlobalSettings>().WebAuthn.ExcludedRegistrationAlgorithms = ["ES256"];
        var response = await client.PutAsJsonAsync("/two-factor/webauthn", new TwoFactorWebAuthnUpdateRequestModel
        {
            Id = 1,
            Name = "Security key",
            DeviceResponse = attestation,
            UserVerificationToken = userVerificationToken,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var user = await factory.GetService<IUserRepository>().GetByEmailAsync(email);
        var provider = user!.GetTwoFactorProvider(TwoFactorProviderType.WebAuthn);
        Assert.False(provider?.MetaData?.ContainsKey("Key1") ?? false);
    }

    [Fact]
    public async Task PasskeyRegistration_EveryAlgorithmExcluded_ReturnsBadRequest()
    {
        await using var factory = CreateFactory(EveryAcceptedAlgorithm());
        var (client, _) = await LoginWithNewAccountAsync(factory);

        var response = await PostAttestationOptionsAsync(client);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertNoRegistrationAlgorithmErrorAsync(response);
    }

    [Fact]
    public async Task TwoFactorRegistration_EveryAlgorithmExcluded_ReturnsBadRequest()
    {
        await using var factory = CreateFactory(EveryAcceptedAlgorithm());
        var (client, _) = await LoginWithNewAccountAsync(factory);
        var userVerificationToken = await GetTwoFactorUserVerificationTokenAsync(client);

        var response = await PostTwoFactorChallengeAsync(client, userVerificationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertNoRegistrationAlgorithmErrorAsync(response);
    }

    /// <summary>
    /// Clients look for this validation error key to show their own text, so the test checks the exact key.
    /// </summary>
    private static async Task AssertNoRegistrationAlgorithmErrorAsync(HttpResponseMessage response)
    {
        var root = await ReadJsonRootAsync(response);
        var errors = root.GetProperty("validationErrors").GetProperty("RegistrationAlgorithms");
        Assert.Equal(1, errors.GetArrayLength());
    }

    private static string[] EveryAcceptedAlgorithm() =>
        [.. WebAuthnCredentialAlgorithms.PreferenceOrder.Select(p => p.Alg.ToString())];

    private static ApiApplicationFactory CreateFactory(IReadOnlyList<string> excludedAlgorithms)
    {
        var factory = new ApiApplicationFactory();
        factory.SubstituteService<IPushNotificationService>(_ => { });
        factory.SubstituteService<ITwoFactorEmailService>(_ => { });
        for (var i = 0; i < excludedAlgorithms.Count; i++)
        {
            factory.UpdateConfiguration($"{_excludedAlgorithmsKey}:{i}", excludedAlgorithms[i]);
        }

        return factory;
    }

    private static async Task<(HttpClient Client, string Email)> LoginWithNewAccountAsync(
        ApiApplicationFactory factory)
    {
        var email = $"webauthn-excluded-{Guid.NewGuid()}@bitwarden.com";
        await factory.LoginWithNewAccount(email, MasterPasswordHash);
        var client = factory.CreateClient();
        await new LoginHelper(factory, client).LoginAsync(email);
        return (client, email);
    }

    private static Task<HttpResponseMessage> PostAttestationOptionsAsync(HttpClient client) =>
        client.PostAsJsonAsync("/webauthn/attestation-options",
            new SecretVerificationRequestModel { MasterPasswordHash = MasterPasswordHash });

    private static async Task<string> GetTwoFactorUserVerificationTokenAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/two-factor/get-webauthn",
            new { MasterPasswordHash = MasterPasswordHash });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var (_, userVerificationToken) = await ReadEnabledAndUserVerificationTokenAsync(response, "webAuthn");
        Assert.False(string.IsNullOrEmpty(userVerificationToken));
        return userVerificationToken;
    }

    private static Task<HttpResponseMessage> PostTwoFactorChallengeAsync(HttpClient client,
        string userVerificationToken) =>
        client.PostAsJsonAsync("/two-factor/get-webauthn-challenge",
            new TwoFactorWebAuthnChallengeRequestModel { UserVerificationToken = userVerificationToken });
}
