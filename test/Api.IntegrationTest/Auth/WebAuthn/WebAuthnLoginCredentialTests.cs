using System.Net;
using System.Text.Json;
using Bit.Api.Auth.Models.Request.Accounts;
using Bit.Api.Auth.Models.Request.WebAuthn;
using Bit.Api.Auth.Models.Response.WebAuthn;
using Bit.Api.IntegrationTest.Factories;
using Bit.Api.IntegrationTest.Helpers;
using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Repositories;
using Bit.Core.Auth.Utilities;
using Bit.Core.Repositories;
using Bit.Core.Utilities;
using Bit.Test.Common.Fakes;
using Bit.Test.Common.Helpers;
using Fido2NetLib;
using Fido2NetLib.Objects;
using Xunit;

namespace Bit.Api.IntegrationTest.Auth.WebAuthn;

/// <summary>
/// Real-crypto coverage for WebAuthn passkey registration (attestation), mirroring
/// Identity.IntegrationTest's WebAuthnGrantValidatorTests coverage for assertion/login.
/// No Fido2NetLib mocking — FakeWebAuthnAuthenticator produces a genuine ECDSA-signed,
/// CBOR-encoded attestation that the real Fido2NetLib library must independently verify.
/// </summary>
public class WebAuthnLoginCredentialTests : IClassFixture<ApiApplicationFactory>, IAsyncLifetime
{
    private const string _rpId = "localhost";
    private const string _origin = "https://localhost:8080";
    private const string _masterPasswordHash = "master_password_hash";

    /// <summary>
    /// The same value as the internal <c>CreateWebAuthnLoginCredentialCommand.MaxCredentialsPerUser</c>.
    /// </summary>
    private const int _maxPasskeysPerUser = 5;

    private readonly HttpClient _client;
    private readonly ApiApplicationFactory _factory;
    private readonly LoginHelper _loginHelper;
    private readonly IWebAuthnCredentialRepository _credentialRepository;
    private readonly IUserRepository _userRepository;

    private string _email = null!;

    public WebAuthnLoginCredentialTests(ApiApplicationFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        _loginHelper = new LoginHelper(_factory, _client);
        _credentialRepository = _factory.GetService<IWebAuthnCredentialRepository>();
        _userRepository = _factory.GetService<IUserRepository>();
    }

    public async Task InitializeAsync()
    {
        _email = $"integration-test{Guid.NewGuid()}@bitwarden.com";
        await _factory.LoginWithNewAccount(_email, _masterPasswordHash);
    }

    public Task DisposeAsync()
    {
        _client.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Register_ValidAttestation_CreatesCredential()
    {
        await _loginHelper.LoginAsync(_email);
        using var authenticator = new FakeWebAuthnAuthenticator();

        var optionsResponse = await PostAttestationOptionsAsync();
        var attestation = authenticator.MakeAttestation(optionsResponse.Options.Challenge, _rpId, _origin);

        var response = await PostCredentialAsync(optionsResponse.Token, attestation);
        var content = await response.Content.ReadAsStringAsync();

        Assert.True(response.IsSuccessStatusCode, $"Expected 200, got {response.StatusCode}. Body: {content}");

        // WebAuthnCredentialResponseModel only has a WebAuthnCredential-accepting constructor, so
        // System.Text.Json can't deserialize it directly (no property-matching ctor) — read the raw JSON instead.
        using var credentialResponse = JsonDocument.Parse(content);
        var responseName = credentialResponse.RootElement.GetProperty("name").GetString();
        var responseId = Guid.Parse(credentialResponse.RootElement.GetProperty("id").GetString()!);
        Assert.Equal("Test Passkey", responseName);

        var user = await _userRepository.GetByEmailAsync(_email);
        Assert.NotNull(user);
        var persistedCredentials = await _credentialRepository.GetManyByUserIdAsync(user.Id);
        var persisted = Assert.Single(persistedCredentials);
        Assert.Equal(responseId, persisted.Id);
        Assert.NotEmpty(persisted.CredentialId);
        Assert.NotEmpty(persisted.PublicKey);
    }

    /// <summary>
    /// The server lists the key algorithms it accepts in order of preference, and the authenticator creates the passkey
    /// with the first one it supports. An authenticator that supports several algorithms gets the server's first
    /// choice, and an authenticator that supports only one of the accepted algorithms still registers.
    /// </summary>
    [Theory]
    [MemberData(nameof(WebAuthnCredentialAlgorithmTestCases.AlgorithmSelectionCases),
        MemberType = typeof(WebAuthnCredentialAlgorithmTestCases))]
    public async Task Register_AuthenticatorAlgorithms_StoresKeyOfFirstPreferredSupportedAlgorithm(
        COSE.Algorithm[] authenticatorAlgorithms, COSE.Algorithm expectedAlgorithm)
    {
        await _loginHelper.LoginAsync(_email);
        var optionsResponse = await PostAttestationOptionsAsync();
        using var authenticator = FakeWebAuthnAuthenticator.ForRegistration(
            optionsResponse.Options.PubKeyCredParams, authenticatorAlgorithms);
        Assert.Equal(expectedAlgorithm, authenticator.Algorithm);
        var attestation = authenticator.MakeAttestation(optionsResponse.Options.Challenge, _rpId, _origin);

        var response = await PostCredentialAsync(optionsResponse.Token, attestation);

        var content = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, content);
        var user = await _userRepository.GetByEmailAsync(_email);
        Assert.NotNull(user);
        var persisted = Assert.Single(await _credentialRepository.GetManyByUserIdAsync(user.Id));
        Assert.Equal(CoreHelpers.Base64UrlEncode(authenticator.GetCosePublicKey()), persisted.PublicKey);

        // The server configuration lists no algorithm, so no passkey needs review.
        using var created = JsonDocument.Parse(content);
        Assert.Equal((int)expectedAlgorithm, created.RootElement.GetProperty("algorithm").GetInt32());
        Assert.False(created.RootElement.GetProperty("needsReview").GetBoolean());

        var listResponse = await _client.GetAsync("/webauthn");
        var listContent = await listResponse.Content.ReadAsStringAsync();
        Assert.True(listResponse.IsSuccessStatusCode, listContent);
        using var list = JsonDocument.Parse(listContent);
        var listed = Assert.Single(list.RootElement.GetProperty("data").EnumerateArray());
        Assert.Equal((int)expectedAlgorithm, listed.GetProperty("algorithm").GetInt32());
        Assert.False(listed.GetProperty("needsReview").GetBoolean());
    }

    [Fact]
    public async Task Register_TamperedAttestation_ThrowsBadRequestException()
    {
        await _loginHelper.LoginAsync(_email);
        using var authenticator = new FakeWebAuthnAuthenticator();

        var optionsResponse = await PostAttestationOptionsAsync();
        // Sign the attestation over a different (wrong) challenge than the one issued by the server,
        // simulating a tampered/invalid device response.
        var wrongChallenge = new byte[optionsResponse.Options.Challenge.Length];
        var attestation = authenticator.MakeAttestation(wrongChallenge, _rpId, _origin);

        var response = await PostCredentialAsync(optionsResponse.Token, attestation);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(WebAuthnRegistrationErrorMessages.VerificationFailed, await response.Content.ReadAsStringAsync());

        var user = await _userRepository.GetByEmailAsync(_email);
        Assert.NotNull(user);
        var persistedCredentials = await _credentialRepository.GetManyByUserIdAsync(user.Id);
        Assert.Empty(persistedCredentials);
    }

    [Fact]
    public async Task Register_MaximumCredentialsReached_ThrowsBadRequestException()
    {
        await _loginHelper.LoginAsync(_email);
        var user = await _userRepository.GetByEmailAsync(_email);
        Assert.NotNull(user);
        for (var i = 0; i < _maxPasskeysPerUser; i++)
        {
            await _credentialRepository.CreateAsync(new WebAuthnCredential
            {
                UserId = user.Id,
                Name = $"Existing Passkey {i}",
                CredentialId = CoreHelpers.Base64UrlEncode(Guid.NewGuid().ToByteArray()),
                PublicKey = "public-key",
                Type = "none",
            });
        }

        using var authenticator = new FakeWebAuthnAuthenticator();
        var optionsResponse = await PostAttestationOptionsAsync();
        var attestation = authenticator.MakeAttestation(optionsResponse.Options.Challenge, _rpId, _origin);

        var response = await PostCredentialAsync(optionsResponse.Token, attestation);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(WebAuthnRegistrationErrorMessages.MaximumCredentialCountExceeded,
            await response.Content.ReadAsStringAsync());
        var persistedCredentials = await _credentialRepository.GetManyByUserIdAsync(user.Id);
        Assert.Equal(_maxPasskeysPerUser, persistedCredentials.Count);
        Assert.DoesNotContain(persistedCredentials,
            c => c.CredentialId == CoreHelpers.Base64UrlEncode(authenticator.CredentialId));
    }

    private async Task<WebAuthnCredentialCreateOptionsResponseModel> PostAttestationOptionsAsync()
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, "/webauthn/attestation-options")
        {
            Content = JsonContent.Create(new SecretVerificationRequestModel
            {
                MasterPasswordHash = _masterPasswordHash,
            }),
        };
        var response = await _client.SendAsync(message);
        response.EnsureSuccessStatusCode();

        var options = await response.Content.ReadFromJsonAsync<WebAuthnCredentialCreateOptionsResponseModel>();
        Assert.NotNull(options);
        return options;
    }

    private async Task<HttpResponseMessage> PostCredentialAsync(
        string token,
        AuthenticatorAttestationRawResponse attestation)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, "/webauthn")
        {
            Content = JsonContent.Create(new WebAuthnLoginCredentialCreateRequestModel
            {
                DeviceResponse = attestation,
                Name = "Test Passkey",
                Token = token,
                SupportsPrf = false,
            }),
        };
        return await _client.SendAsync(message);
    }
}
