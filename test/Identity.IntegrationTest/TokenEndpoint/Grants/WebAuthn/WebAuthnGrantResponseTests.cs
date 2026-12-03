using System.Text.Json;
using Bit.Core.Auth.Repositories;
using Bit.Core.Enums;
using Bit.Core.KeyManagement.Kdf;
using Bit.Core.Repositories;
using Bit.IntegrationTestCommon.Factories;
using Bit.Test.Common.Fakes;
using Bit.Test.Common.Helpers;
using Xunit;
using static Bit.Identity.IntegrationTest.Helpers.TokenResponseAssertions;
using static Bit.Identity.IntegrationTest.Helpers.UserTestHelpers;
using static Bit.Identity.IntegrationTest.Helpers.WebAuthnGrantTestHelpers;

#nullable enable

namespace Bit.Identity.IntegrationTest.TokenEndpoint.Grants.WebAuthn;

/// <summary>
/// Integration tests for a successful <c>webauthn</c> grant: the response body, and what a passkey login records for
/// the user and the passkey.
/// </summary>
public class WebAuthnGrantResponseTests
{
    /// <summary>
    /// A passkey login returns the tokens and the account data that the client needs to unlock the vault.
    /// </summary>
    [Fact]
    public async Task WebAuthnGrant_Success_ReturnsLoginResponse()
    {
        using var factory = new IdentityApplicationFactory();
        using var authenticator = new FakeWebAuthnAuthenticator();
        var user = await RegisterUserWithPasskeyAsync(factory, authenticator);
        var (token, deviceResponse) = await SignLoginAsync(factory, authenticator, user.Id);

        var context = await PostWebAuthnAsync(factory, token, deviceResponse);

        using var body = await AssertDefaultTokenBodyAsync(context);
        var root = body.RootElement;
        var expectedFields = new[]
        {
            "access_token", "expires_in", "refresh_token", "scope", "token_type", "AccountKeys",
            "ForcePasswordReset", "Kdf", "KdfIterations", "KdfMemory", "KdfParallelism", "Key",
            "MasterPasswordPolicy", "PrivateKey", "UserDecryptionOptions",
        };
        Assert.Equal(expectedFields.Order(StringComparer.Ordinal),
            root.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        AssertRefreshTokenExists(root);
        Assert.Equal(user.Key, AssertHelper.AssertJsonProperty(root, "Key", JsonValueKind.String).GetString());
        Assert.Equal(user.PrivateKey,
            AssertHelper.AssertJsonProperty(root, "PrivateKey", JsonValueKind.String).GetString());
        AssertHelper.AssertJsonProperty(root, "ForcePasswordReset", JsonValueKind.False);
        Assert.Equal((int)KdfType.PBKDF2_SHA256,
            AssertHelper.AssertJsonProperty(root, "Kdf", JsonValueKind.Number).GetInt32());
        Assert.Equal(KdfConstants.PBKDF2_ITERATIONS.Default,
            AssertHelper.AssertJsonProperty(root, "KdfIterations", JsonValueKind.Number).GetInt32());
    }

    /// <summary>
    /// A passkey login logs a login event for the user.
    /// </summary>
    [Fact]
    public async Task WebAuthnGrant_LogsLoginEvent()
    {
        using var factory = new IdentityApplicationFactory();
        using var authenticator = new FakeWebAuthnAuthenticator();
        var user = await RegisterUserWithPasskeyAsync(factory, authenticator);
        var (token, deviceResponse) = await SignLoginAsync(factory, authenticator, user.Id);
        Assert.Equal(0, await CountUserEventsAsync(factory, user.Id, EventType.User_LoggedIn));

        var context = await PostWebAuthnAsync(factory, token, deviceResponse);

        using var body = await AssertDefaultTokenBodyAsync(context);
        Assert.Equal(1, await CountUserEventsAsync(factory, user.Id, EventType.User_LoggedIn));
    }

    /// <summary>
    /// A passkey login resets the failed login count of the user to 0.
    /// </summary>
    [Fact]
    public async Task WebAuthnGrant_ResetsFailedLoginCount()
    {
        using var factory = new IdentityApplicationFactory();
        using var authenticator = new FakeWebAuthnAuthenticator();
        var user = await RegisterUserWithPasskeyAsync(factory, authenticator);
        await UpdateUserAsync(factory, user.Id, u => u.FailedLoginCount = 2);
        var (token, deviceResponse) = await SignLoginAsync(factory, authenticator, user.Id);

        var context = await PostWebAuthnAsync(factory, token, deviceResponse);

        using var body = await AssertDefaultTokenBodyAsync(context);
        var userAfter = await factory.Services.GetRequiredService<IUserRepository>().GetByIdAsync(user.Id);
        Assert.Equal(0, userAfter!.FailedLoginCount);
    }

    /// <summary>
    /// A passkey login from a device that the user has not used before saves the device to the user.
    /// </summary>
    [Fact]
    public async Task WebAuthnGrant_NewDevice_IsSavedToUser()
    {
        using var factory = new IdentityApplicationFactory();
        using var authenticator = new FakeWebAuthnAuthenticator();
        var user = await RegisterUserWithPasskeyAsync(factory, authenticator);
        var deviceRepository = factory.Services.GetRequiredService<IDeviceRepository>();
        Assert.Empty(await deviceRepository.GetManyByUserIdAsync(user.Id));
        var (token, deviceResponse) = await SignLoginAsync(factory, authenticator, user.Id);

        var context = await PostWebAuthnAsync(factory, token, deviceResponse,
            deviceIdentifier: "new-device-identifier", deviceType: DeviceType.Android, deviceName: "android");

        using var body = await AssertDefaultTokenBodyAsync(context);
        var device = Assert.Single(await deviceRepository.GetManyByUserIdAsync(user.Id));
        Assert.Equal("new-device-identifier", device.Identifier);
        Assert.Equal(DeviceType.Android, device.Type);
        Assert.Equal("android", device.Name);
    }

    /// <summary>
    /// A passkey login saves the signature counter of the assertion. The next login must send a higher counter, so
    /// that the server can detect a copied authenticator.
    /// </summary>
    [Fact]
    public async Task WebAuthnGrant_SavesSignatureCounter()
    {
        using var factory = new IdentityApplicationFactory();
        using var authenticator = new FakeWebAuthnAuthenticator();
        var user = await RegisterUserWithPasskeyAsync(factory, authenticator);
        var credentialRepository = factory.Services.GetRequiredService<IWebAuthnCredentialRepository>();
        Assert.Equal(0, Assert.Single(await credentialRepository.GetManyByUserIdAsync(user.Id)).Counter);
        var (token, deviceResponse) = await SignLoginAsync(factory, authenticator, user.Id);

        var context = await PostWebAuthnAsync(factory, token, deviceResponse);

        using var body = await AssertDefaultTokenBodyAsync(context);
        Assert.Equal(1, Assert.Single(await credentialRepository.GetManyByUserIdAsync(user.Id)).Counter);
    }
}
