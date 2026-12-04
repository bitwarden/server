using System.Globalization;
using System.Text.Json;
using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models.Api.Response.Accounts;
using Bit.Core.Auth.Models.Business.Tokenables;
using Bit.Core.Auth.Repositories;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Tokens;
using Bit.Core.Utilities;
using Bit.IntegrationTestCommon.Factories;
using Bit.Test.Common.Fakes;
using Fido2NetLib;
using Xunit;
using static Bit.Identity.IntegrationTest.Helpers.PasswordGrantTestHelpers;

#nullable enable

namespace Bit.Identity.IntegrationTest.Helpers;

/// <summary>
/// Arrange and act helpers for tests of the <c>webauthn</c> grant, which logs a user in with a passkey.
/// </summary>
public static class WebAuthnGrantTestHelpers
{
    /// <summary>
    /// The relying party ID that the test server expects in a passkey assertion.
    /// </summary>
    public const string RpId = "localhost";

    /// <summary>
    /// The web vault origin that the test server accepts in a passkey assertion.
    /// </summary>
    public const string Origin = "https://localhost:8080";

    /// <summary>
    /// Registers the default user and saves a passkey of the given authenticator to that user.
    /// </summary>
    /// <param name="changeCredential">Changes the passkey before the repository saves it.</param>
    public static async Task<User> RegisterUserWithPasskeyAsync(IdentityApplicationFactory factory,
        FakeWebAuthnAuthenticator authenticator, Action<WebAuthnCredential>? changeCredential = null)
    {
        var user = await RegisterUserAsync(factory);
        await SavePasskeyAsync(factory, user.Id, authenticator, changeCredential);
        return user;
    }

    /// <summary>
    /// Saves a passkey of the given authenticator to the user.
    /// </summary>
    /// <param name="changeCredential">Changes the passkey before the repository saves it.</param>
    public static async Task<WebAuthnCredential> SavePasskeyAsync(IdentityApplicationFactory factory, Guid userId,
        FakeWebAuthnAuthenticator authenticator, Action<WebAuthnCredential>? changeCredential = null)
    {
        var credential = new WebAuthnCredential
        {
            UserId = userId,
            Name = "test-credential",
            CredentialId = CoreHelpers.Base64UrlEncode(authenticator.CredentialId),
            PublicKey = CoreHelpers.Base64UrlEncode(authenticator.GetCosePublicKey()),
            Counter = 0,
            Type = "public-key",
            AaGuid = Guid.Empty,
            SupportsPrf = false,
        };
        changeCredential?.Invoke(credential);
        return await factory.Services.GetRequiredService<IWebAuthnCredentialRepository>().CreateAsync(credential);
    }

    /// <summary>
    /// Gets passkey login assertion options, and the token that carries them, from the assertion options endpoint.
    /// </summary>
    public static async Task<WebAuthnLoginAssertionOptionsResponseModel> GetAssertionOptionsAsync(
        IdentityApplicationFactory factory)
    {
        using var client = factory.CreateClient();
        var response = await client.GetAsync("/accounts/webauthn/assertion-options");
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var options = await response.Content.ReadFromJsonAsync<WebAuthnLoginAssertionOptionsResponseModel>();
        Assert.NotNull(options);
        return options;
    }

    /// <summary>
    /// Signs a passkey assertion of the challenge in the given options, and serializes it as the
    /// <c>deviceResponse</c> field of a <c>webauthn</c> grant request.
    /// </summary>
    /// <param name="userHandle">The user handle that the assertion names. A null value leaves it out.</param>
    /// <param name="userVerified">
    /// When <c>false</c>, the assertion says that the authenticator did not verify the user.
    /// </param>
    public static string SignDeviceResponse(FakeWebAuthnAuthenticator authenticator, AssertionOptions options,
        byte[]? userHandle, string origin = Origin, bool userVerified = true)
    {
        var assertion = authenticator.MakeAssertion(options.Challenge, RpId, origin, userHandle,
            userVerified: userVerified);
        return JsonSerializer.Serialize(assertion);
    }

    /// <summary>
    /// Creates an assertion options token as the server does, so that a test can set the scope and the expiration
    /// date.
    /// </summary>
    /// <param name="changeToken">Changes the token before the server protects it.</param>
    public static string ProtectAssertionOptionsToken(IdentityApplicationFactory factory, AssertionOptions options,
        WebAuthnLoginAssertionOptionsScope scope, Action<WebAuthnLoginAssertionOptionsTokenable>? changeToken = null)
    {
        var token = new WebAuthnLoginAssertionOptionsTokenable(scope, options);
        changeToken?.Invoke(token);
        return factory.Services
            .GetRequiredService<IDataProtectorTokenFactory<WebAuthnLoginAssertionOptionsTokenable>>()
            .Protect(token);
    }

    /// <summary>
    /// Gets assertion options from the server and signs the challenge with the passkey of the given user.
    /// </summary>
    /// <returns>The token and the device response of a valid <c>webauthn</c> grant request.</returns>
    public static async Task<(string Token, string DeviceResponse)> SignLoginAsync(
        IdentityApplicationFactory factory, FakeWebAuthnAuthenticator authenticator, Guid userId)
    {
        var options = await GetAssertionOptionsAsync(factory);
        return (options.Token, SignDeviceResponse(authenticator, options.Options, userId.ToByteArray()));
    }

    /// <summary>
    /// Sends a <c>webauthn</c> grant request to the token endpoint. A null token or device response leaves that field
    /// out of the request.
    /// </summary>
    /// <param name="includeDevice">
    /// When <c>false</c>, the request omits the device type, identifier, and name.
    /// </param>
    public static async Task<HttpContext> PostWebAuthnAsync(
        IdentityApplicationFactory factory,
        string? token,
        string? deviceResponse,
        string deviceIdentifier = IdentityApplicationFactory.DefaultDeviceIdentifier,
        DeviceType deviceType = DefaultDeviceType,
        string deviceName = DefaultDeviceName,
        bool includeDevice = true)
    {
        var form = new Dictionary<string, string>
        {
            { "scope", "api offline_access" },
            { "client_id", BitwardenClient.Web },
            { "grant_type", "webauthn" },
        };
        if (token != null)
        {
            form.Add("token", token);
        }
        if (deviceResponse != null)
        {
            form.Add("deviceResponse", deviceResponse);
        }
        if (includeDevice)
        {
            form.Add("deviceType", ((int)deviceType).ToString(CultureInfo.InvariantCulture));
            form.Add("deviceIdentifier", deviceIdentifier);
            form.Add("deviceName", deviceName);
        }

        return await factory.Server.PostAsync("/connect/token", new FormUrlEncodedContent(form));
    }
}
