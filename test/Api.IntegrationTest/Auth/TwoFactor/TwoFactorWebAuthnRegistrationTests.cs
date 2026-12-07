using System.Net;
using Bit.Api.Auth.Models.Request;
using Bit.Api.IntegrationTest.Factories;
using Bit.Api.IntegrationTest.Helpers;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models;
using Bit.Core.Auth.Services;
using Bit.Core.Platform.Push;
using Bit.Core.Repositories;
using Bit.Test.Common.Fakes;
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
    /// server's first choice, and an authenticator that supports only one still registers.
    /// </summary>
    [Theory]
    [InlineData(new[] { COSE.Algorithm.ES256 }, COSE.Algorithm.ES256)]
    [InlineData(new[] { COSE.Algorithm.ES384 }, COSE.Algorithm.ES384)]
    [InlineData(new[] { COSE.Algorithm.ES256, COSE.Algorithm.ES384 }, COSE.Algorithm.ES384)]
    [InlineData(new[] { COSE.Algorithm.ES256, COSE.Algorithm.ES384, COSE.Algorithm.ES512 }, COSE.Algorithm.ES512)]
    [InlineData(new[] { COSE.Algorithm.RS256 }, COSE.Algorithm.RS256)]
    [InlineData(new[] { COSE.Algorithm.ES256, COSE.Algorithm.RS256 }, COSE.Algorithm.RS256)]
    public async Task Register_AuthenticatorAlgorithms_StoresKeyOfFirstPreferredSupportedAlgorithm(
        COSE.Algorithm[] authenticatorAlgorithms, COSE.Algorithm expectedAlgorithm)
    {
        var userVerificationToken = await GetUserVerificationTokenAsync();
        var options = await GetChallengeOptionsAsync(userVerificationToken);
        using var authenticator = FakeWebAuthnAuthenticator.ForRegistration(
            options.PubKeyCredParams, authenticatorAlgorithms);
        var attestation = authenticator.MakeAttestation(options.Challenge, _rpId, _origin);

        var response = await _client.PutAsJsonAsync("/two-factor/webauthn",
            new
            {
                Id = 1,
                Name = "Security key",
                DeviceResponse = attestation,
                UserVerificationToken = userVerificationToken,
            });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(expectedAlgorithm, authenticator.Algorithm);
        var user = await _userRepository.GetByEmailAsync(_userEmail);
        var provider = user!.GetTwoFactorProvider(TwoFactorProviderType.WebAuthn);
        Assert.NotNull(provider);
        Assert.True(provider.Enabled);
        var key = new TwoFactorProvider.WebAuthnData((dynamic)provider.MetaData["Key1"]);
        Assert.Equal(authenticator.GetCosePublicKey(), key.PublicKey);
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
