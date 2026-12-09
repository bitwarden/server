using System.Net;
using System.Text.Json;
using Bit.Api.Auth.Models.Request;
using Bit.Api.IntegrationTest.Factories;
using Bit.Api.IntegrationTest.Helpers;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models;
using Bit.Core.Auth.Services;
using Bit.Core.Platform.Push;
using Bit.Core.Repositories;
using Bit.Test.Common.Fakes;
using Bit.Test.Common.Helpers;
using Fido2NetLib;
using Fido2NetLib.Objects;
using Xunit;
using static Bit.Api.IntegrationTest.Auth.Helpers.TwoFactorTestHelpers;

namespace Bit.Api.IntegrationTest.Auth.TwoFactor;

/// <summary>
/// Registers two-step login WebAuthn keys through the real challenge and update endpoints. No registration command is
/// substituted: <see cref="FakeWebAuthnAuthenticator"/> signs a real attestation that Fido2NetLib verifies.
/// </summary>
public class TwoFactorWebAuthnRegistrationTests : IClassFixture<ApiApplicationFactory>, IAsyncLifetime
{
    private const string _rpId = "localhost";
    private const string _origin = "https://localhost:8080";

    private readonly HttpClient _client;
    private readonly ApiApplicationFactory _factory;
    private readonly LoginHelper _loginHelper;
    private readonly IUserRepository _userRepository;

    private string _userEmail = null!;

    public TwoFactorWebAuthnRegistrationTests(ApiApplicationFactory factory)
    {
        _factory = factory;
        _factory.SubstituteService<IPushNotificationService>(_ => { });
        _factory.SubstituteService<ITwoFactorEmailService>(_ => { });
        _client = factory.CreateClient();
        _loginHelper = new LoginHelper(_factory, _client);
        _userRepository = _factory.GetService<IUserRepository>();
    }

    public async Task InitializeAsync()
    {
        _userEmail = $"two-factor-{Guid.NewGuid()}@bitwarden.com";
        await _factory.LoginWithNewAccount(_userEmail);
        await _loginHelper.LoginAsync(_userEmail);
    }

    public Task DisposeAsync()
    {
        _client.Dispose();
        return Task.CompletedTask;
    }

    /// <summary>
    /// The server lists the key algorithms it accepts in order of preference, and the authenticator creates the
    /// two-step login key with the first one it supports. An authenticator that supports several algorithms gets the
    /// server's first choice, and an authenticator that supports only one of the accepted algorithms still registers.
    /// </summary>
    [Theory]
    [MemberData(nameof(WebAuthnCredentialAlgorithmTestCases.AlgorithmSelectionCases),
        MemberType = typeof(WebAuthnCredentialAlgorithmTestCases))]
    public async Task Register_AuthenticatorAlgorithms_StoresKeyOfFirstPreferredSupportedAlgorithm(
        COSE.Algorithm[] authenticatorAlgorithms, COSE.Algorithm expectedAlgorithm)
    {
        var userVerificationToken = await GetUserVerificationTokenAsync();
        var options = await GetChallengeOptionsAsync(userVerificationToken);
        using var authenticator = FakeWebAuthnAuthenticator.ForRegistration(
            options.PubKeyCredParams, authenticatorAlgorithms);
        Assert.Equal(expectedAlgorithm, authenticator.Algorithm);
        var attestation = authenticator.MakeAttestation(options.Challenge, _rpId, _origin);

        var response = await _client.PutAsJsonAsync("/two-factor/webauthn",
            new TwoFactorWebAuthnUpdateRequestModel
            {
                Id = 1,
                Name = "Security key",
                DeviceResponse = attestation,
                UserVerificationToken = userVerificationToken,
            });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var user = await _userRepository.GetByEmailAsync(_userEmail);
        var provider = user!.GetTwoFactorProvider(TwoFactorProviderType.WebAuthn);
        Assert.NotNull(provider);
        Assert.True(provider.Enabled);
        var key = new TwoFactorProvider.WebAuthnData((dynamic)provider.MetaData["Key1"]);
        Assert.Equal(authenticator.GetCosePublicKey(), key.PublicKey);

        // The server configuration lists no algorithm, so no key needs review.
        var updated = await ReadJsonRootAsync(response);
        var listedKey = Assert.Single(updated.GetProperty("webAuthn").GetProperty("keys").EnumerateArray());
        Assert.Equal((int)expectedAlgorithm, listedKey.GetProperty("algorithm").GetInt32());
        Assert.False(listedKey.GetProperty("needsReview").GetBoolean());

        var getResponse = await _client.PostAsJsonAsync("/two-factor/get-webauthn",
            new { MasterPasswordHash = MasterPasswordHash });
        Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
        var readKey = Assert.Single(
            (await ReadJsonRootAsync(getResponse)).GetProperty("webAuthn").GetProperty("keys").EnumerateArray());
        Assert.Equal((int)expectedAlgorithm, readKey.GetProperty("algorithm").GetInt32());
        Assert.False(readKey.GetProperty("needsReview").GetBoolean());

        var providersResponse = await _client.GetAsync("/two-factor");
        var providersContent = await providersResponse.Content.ReadAsStringAsync();
        Assert.True(providersResponse.IsSuccessStatusCode, providersContent);
        using var providers = JsonDocument.Parse(providersContent);
        var webAuthnProvider = Assert.Single(providers.RootElement.GetProperty("data").EnumerateArray(),
            p => p.GetProperty("type").GetInt32() == (int)TwoFactorProviderType.WebAuthn);
        Assert.False(webAuthnProvider.GetProperty("webAuthnKeysNeedReview").GetBoolean());
    }

    private async Task<string> GetUserVerificationTokenAsync()
    {
        var response = await _client.PostAsJsonAsync("/two-factor/get-webauthn",
            new { MasterPasswordHash = MasterPasswordHash });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var (_, userVerificationToken) = await ReadEnabledAndUserVerificationTokenAsync(response, "webAuthn");
        Assert.False(string.IsNullOrEmpty(userVerificationToken));
        return userVerificationToken;
    }

    private async Task<CredentialCreateOptions> GetChallengeOptionsAsync(string userVerificationToken)
    {
        var response = await _client.PostAsJsonAsync("/two-factor/get-webauthn-challenge",
            new TwoFactorWebAuthnChallengeRequestModel { UserVerificationToken = userVerificationToken });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var root = await ReadJsonRootAsync(response);
        return CredentialCreateOptions.FromJson(root.GetProperty("options").GetRawText());
    }
}
