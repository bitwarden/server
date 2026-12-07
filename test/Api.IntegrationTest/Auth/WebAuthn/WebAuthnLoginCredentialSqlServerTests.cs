using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using Bit.Api.Auth.Models.Request.Accounts;
using Bit.Api.Auth.Models.Request.WebAuthn;
using Bit.Api.Auth.Models.Response.WebAuthn;
using Bit.Api.IntegrationTest.Factories;
using Bit.Core.Auth.Models.Api.Response.Accounts;
using Bit.Core.Auth.Repositories;
using Bit.Core.Enums;
using Bit.Core.Repositories;
using Bit.Core.Utilities;
using Bit.IntegrationTestCommon.Factories;
using Bit.Test.Common.Fakes;
using Duende.IdentityModel;
using Fido2NetLib.Objects;
using Xunit;

namespace Bit.Api.IntegrationTest.Auth.WebAuthn;

/// <summary>
/// Log in with passkey on SQL Server, which enforces the lengths of columns and stored procedure parameters. SQLite,
/// the default test database, does not enforce them.
/// </summary>
public class WebAuthnLoginCredentialSqlServerTests
{
    private const string _rpId = "localhost";
    private const string _origin = "https://localhost:8080";
    private const string _masterPasswordHash = "master_password_hash";

    /// <summary>
    /// A user registers an RS256 login passkey and logs in with it. The stored public key, which is longer than 256
    /// characters, stays whole when the login saves the signature counter.
    /// </summary>
    [Fact(Skip = "Needs SQL Server. To run it, set globalSettings:sqlServer:connectionString in the Identity user " +
                 "secrets and remove Skip.")]
    public async Task RegisterAndLogin_Rs256Passkey_KeepsWholePublicKey()
    {
        await using var factory = new SqlServerApiApplicationFactory();
        using var client = factory.CreateClient();
        var email = $"integration-test{Guid.NewGuid()}@bitwarden.com";
        var (accessToken, _) = await factory.LoginWithNewAccount(email, _masterPasswordHash);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        var createOptions = await PostAttestationOptionsAsync(client);
        using var authenticator = FakeWebAuthnAuthenticator.ForRegistration(
            createOptions.Options.PubKeyCredParams, [COSE.Algorithm.RS256]);
        var registerResponse = await client.PostAsJsonAsync("/webauthn", new WebAuthnLoginCredentialCreateRequestModel
        {
            DeviceResponse = authenticator.MakeAttestation(createOptions.Options.Challenge, _rpId, _origin),
            Name = "Test Passkey",
            Token = createOptions.Token,
            SupportsPrf = false,
        });
        Assert.True(registerResponse.IsSuccessStatusCode, await registerResponse.Content.ReadAsStringAsync());

        var user = await factory.GetService<IUserRepository>().GetByEmailAsync(email);
        Assert.NotNull(user);
        var credentialRepository = factory.GetService<IWebAuthnCredentialRepository>();
        var publicKey = CoreHelpers.Base64UrlEncode(authenticator.GetCosePublicKey());
        Assert.True(publicKey.Length > 256);
        Assert.Equal(publicKey, Assert.Single(await credentialRepository.GetManyByUserIdAsync(user.Id)).PublicKey);

        using var identityClient = factory.Identity.CreateClient();
        var assertionOptions = await identityClient.GetFromJsonAsync<WebAuthnLoginAssertionOptionsResponseModel>(
            "/accounts/webauthn/assertion-options");
        Assert.NotNull(assertionOptions);
        var assertion = authenticator.MakeAssertion(
            assertionOptions.Options.Challenge, _rpId, _origin, userHandle: user.Id.ToByteArray());
        var loginResponse = await identityClient.PostAsync("/connect/token", new FormUrlEncodedContent(
            new Dictionary<string, string>
            {
                { OidcConstants.TokenRequest.GrantType, "webauthn" },
                { OidcConstants.TokenRequest.ClientId, "web" },
                { "scope", "api offline_access" },
                { "deviceIdentifier", IdentityApplicationFactory.DefaultDeviceIdentifier },
                { "deviceType", ((int)DeviceType.ChromeBrowser).ToString(CultureInfo.InvariantCulture) },
                { "deviceName", "chrome" },
                { "token", assertionOptions.Token },
                { "deviceResponse", JsonSerializer.Serialize(assertion) },
            }));
        var loginContent = await loginResponse.Content.ReadAsStringAsync();
        Assert.True(loginResponse.IsSuccessStatusCode, loginContent);
        Assert.Contains("access_token", loginContent);

        var stored = Assert.Single(await credentialRepository.GetManyByUserIdAsync(user.Id));
        Assert.Equal(publicKey, stored.PublicKey);
        Assert.Equal(1, stored.Counter);
    }

    private static async Task<WebAuthnCredentialCreateOptionsResponseModel> PostAttestationOptionsAsync(
        HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/webauthn/attestation-options", new SecretVerificationRequestModel
        {
            MasterPasswordHash = _masterPasswordHash,
        });
        response.EnsureSuccessStatusCode();
        var options = await response.Content.ReadFromJsonAsync<WebAuthnCredentialCreateOptionsResponseModel>();
        Assert.NotNull(options);
        return options;
    }
}
