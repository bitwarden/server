using Bit.Core.Auth.Enums;
using Bit.IntegrationTestCommon.Factories;
using Bit.Test.Common.Fakes;
using Xunit;
using static Bit.Identity.IntegrationTest.Helpers.PasswordGrantTestHelpers;
using static Bit.Identity.IntegrationTest.Helpers.TokenResponseAssertions;
using static Bit.Identity.IntegrationTest.Helpers.WebAuthnGrantTestHelpers;

#nullable enable

namespace Bit.Identity.IntegrationTest.TokenEndpoint.Grants.WebAuthn;

/// <summary>
/// Integration tests for <c>webauthn</c> grant requests that the token endpoint rejects. A passkey login sends two
/// fields: the token that the assertion options endpoint issued, and the assertion that the passkey signed.
/// </summary>
public class WebAuthnGrantRejectionTests
{
    /// <summary>
    /// A request without a token is rejected.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public async Task WebAuthnGrant_MissingToken_IsRejected(string? token)
    {
        using var factory = new IdentityApplicationFactory();
        using var authenticator = new FakeWebAuthnAuthenticator();
        var user = await RegisterUserWithPasskeyAsync(factory, authenticator);
        var (_, deviceResponse) = await SignLoginAsync(factory, authenticator, user.Id);

        var context = await PostWebAuthnAsync(factory, token, deviceResponse);

        await AssertInvalidGrantAsync(context);
    }

    /// <summary>
    /// A request without a signed assertion is rejected.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public async Task WebAuthnGrant_MissingAssertion_IsRejected(string? deviceResponse)
    {
        using var factory = new IdentityApplicationFactory();
        using var authenticator = new FakeWebAuthnAuthenticator();
        var user = await RegisterUserWithPasskeyAsync(factory, authenticator);
        var (token, _) = await SignLoginAsync(factory, authenticator, user.Id);

        var context = await PostWebAuthnAsync(factory, token, deviceResponse);

        await AssertInvalidGrantAsync(context);
    }

    /// <summary>
    /// An assertion that is the JSON value <c>null</c> is rejected.
    /// </summary>
    [Fact]
    public async Task WebAuthnGrant_AssertionIsJsonNull_IsRejected()
    {
        using var factory = new IdentityApplicationFactory();
        using var authenticator = new FakeWebAuthnAuthenticator();
        var user = await RegisterUserWithPasskeyAsync(factory, authenticator);
        var (token, _) = await SignLoginAsync(factory, authenticator, user.Id);

        var context = await PostWebAuthnAsync(factory, token, "null");

        await AssertErrorAsync(context, "invalid_request");
    }

    /// <summary>
    /// A token that the server did not issue is rejected.
    /// </summary>
    [Fact]
    public async Task WebAuthnGrant_UnknownToken_IsRejected()
    {
        using var factory = new IdentityApplicationFactory();
        using var authenticator = new FakeWebAuthnAuthenticator();
        var user = await RegisterUserWithPasskeyAsync(factory, authenticator);
        var (_, deviceResponse) = await SignLoginAsync(factory, authenticator, user.Id);

        var context = await PostWebAuthnAsync(factory, "not-a-real-token", deviceResponse);

        await AssertErrorAsync(context, "invalid_request");
    }

    /// <summary>
    /// A token is valid only until its expiration date.
    /// </summary>
    [Fact]
    public async Task WebAuthnGrant_ExpiredToken_IsRejected()
    {
        using var factory = new IdentityApplicationFactory();
        using var authenticator = new FakeWebAuthnAuthenticator();
        var user = await RegisterUserWithPasskeyAsync(factory, authenticator);
        var options = await GetAssertionOptionsAsync(factory);
        var expiredToken = ProtectAssertionOptionsToken(factory, options.Options,
            WebAuthnLoginAssertionOptionsScope.Authentication,
            t => t.ExpirationDate = DateTime.UtcNow.AddMinutes(-1));

        var context = await PostWebAuthnAsync(factory, expiredToken,
            SignDeviceResponse(authenticator, options.Options, user.Id.ToByteArray()));

        await AssertErrorAsync(context, "invalid_request");
    }

    /// <summary>
    /// The server also issues assertion options tokens to register a passkey and to change the keys of a passkey.
    /// Only a token issued for login can log in.
    /// </summary>
    [Theory]
    [InlineData(WebAuthnLoginAssertionOptionsScope.PrfRegistration)]
    [InlineData(WebAuthnLoginAssertionOptionsScope.UpdateKeySet)]
    public async Task WebAuthnGrant_TokenOfAnotherScope_IsRejected(WebAuthnLoginAssertionOptionsScope scope)
    {
        using var factory = new IdentityApplicationFactory();
        using var authenticator = new FakeWebAuthnAuthenticator();
        var user = await RegisterUserWithPasskeyAsync(factory, authenticator);
        var options = await GetAssertionOptionsAsync(factory);
        var otherScopeToken = ProtectAssertionOptionsToken(factory, options.Options, scope);

        var context = await PostWebAuthnAsync(factory, otherScopeToken,
            SignDeviceResponse(authenticator, options.Options, user.Id.ToByteArray()));

        await AssertErrorAsync(context, "invalid_request");
    }

    /// <summary>
    /// A login challenge works only once, so a captured token cannot log in again with a new assertion.
    /// </summary>
    [Fact]
    public async Task WebAuthnGrant_UsedChallenge_IsRejected()
    {
        using var factory = new IdentityApplicationFactory();
        using var authenticator = new FakeWebAuthnAuthenticator();
        var user = await RegisterUserWithPasskeyAsync(factory, authenticator);
        var options = await GetAssertionOptionsAsync(factory);
        var firstContext = await PostWebAuthnAsync(factory, options.Token,
            SignDeviceResponse(authenticator, options.Options, user.Id.ToByteArray()));
        using var firstBody = await AssertDefaultTokenBodyAsync(firstContext);

        // A new assertion has a higher signature counter, so only the used challenge can cause the rejection.
        var context = await PostWebAuthnAsync(factory, options.Token,
            SignDeviceResponse(authenticator, options.Options, user.Id.ToByteArray()));

        await AssertInvalidGrantAsync(context);
    }

    /// <summary>
    /// The assertion must sign the challenge in the token that the request sends.
    /// </summary>
    [Fact]
    public async Task WebAuthnGrant_AssertionOfAnotherChallenge_IsRejected()
    {
        using var factory = new IdentityApplicationFactory();
        using var authenticator = new FakeWebAuthnAuthenticator();
        var user = await RegisterUserWithPasskeyAsync(factory, authenticator);
        var options = await GetAssertionOptionsAsync(factory);
        var otherOptions = await GetAssertionOptionsAsync(factory);

        var context = await PostWebAuthnAsync(factory, options.Token,
            SignDeviceResponse(authenticator, otherOptions.Options, user.Id.ToByteArray()));

        await AssertInvalidGrantAsync(context);
    }

    /// <summary>
    /// A passkey logs in only the user that it belongs to. An assertion that names another user in its user handle
    /// is rejected.
    /// </summary>
    [Fact]
    public async Task WebAuthnGrant_PasskeyOfAnotherUser_IsRejected()
    {
        using var factory = new IdentityApplicationFactory();
        using var authenticator = new FakeWebAuthnAuthenticator();
        await RegisterUserWithPasskeyAsync(factory, authenticator);
        var otherUser = await RegisterUserAsync(factory, "other@email.qa");

        var (token, deviceResponse) = await SignLoginAsync(factory, authenticator, otherUser.Id);
        var context = await PostWebAuthnAsync(factory, token, deviceResponse);

        await AssertInvalidGrantAsync(context);
    }

    /// <summary>
    /// The server finds the user by the user handle of the assertion. An assertion that names a user ID with no user
    /// is rejected.
    /// </summary>
    [Fact]
    public async Task WebAuthnGrant_UnknownUser_IsRejected()
    {
        using var factory = new IdentityApplicationFactory();
        using var authenticator = new FakeWebAuthnAuthenticator();
        await RegisterUserWithPasskeyAsync(factory, authenticator);

        var (token, deviceResponse) = await SignLoginAsync(factory, authenticator, Guid.NewGuid());
        var context = await PostWebAuthnAsync(factory, token, deviceResponse);

        await AssertInvalidGrantAsync(context);
    }

    /// <summary>
    /// The server sets the user handle of a passkey to the user ID when the user registers the passkey. An assertion
    /// without a user handle, or with a user handle that is not a user ID, is rejected.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData(new byte[] { 1, 2, 3 })]
    public async Task WebAuthnGrant_UserHandleNotGuid_IsRejected(byte[]? userHandle)
    {
        using var factory = new IdentityApplicationFactory();
        using var authenticator = new FakeWebAuthnAuthenticator();
        await RegisterUserWithPasskeyAsync(factory, authenticator);
        var options = await GetAssertionOptionsAsync(factory);

        var context = await PostWebAuthnAsync(factory, options.Token,
            SignDeviceResponse(authenticator, options.Options, userHandle));

        await AssertInvalidGrantAsync(context);
    }

    /// <summary>
    /// The assertion must have a valid signature from the saved public key of the passkey.
    /// </summary>
    [Fact]
    public async Task WebAuthnGrant_SignatureOfAnotherKey_IsRejected()
    {
        using var factory = new IdentityApplicationFactory();
        using var authenticator = new FakeWebAuthnAuthenticator();
        var user = await RegisterUserWithPasskeyAsync(factory, authenticator);
        using var otherKeyAuthenticator = new FakeWebAuthnAuthenticator(authenticator.CredentialId);

        var (token, deviceResponse) = await SignLoginAsync(factory, otherKeyAuthenticator, user.Id);
        var context = await PostWebAuthnAsync(factory, token, deviceResponse);

        await AssertInvalidGrantAsync(context);
    }

    /// <summary>
    /// The assertion must come from a web vault origin that the server accepts.
    /// </summary>
    [Fact]
    public async Task WebAuthnGrant_OtherOrigin_IsRejected()
    {
        using var factory = new IdentityApplicationFactory();
        using var authenticator = new FakeWebAuthnAuthenticator();
        var user = await RegisterUserWithPasskeyAsync(factory, authenticator);
        var options = await GetAssertionOptionsAsync(factory);

        var context = await PostWebAuthnAsync(factory, options.Token,
            SignDeviceResponse(authenticator, options.Options, user.Id.ToByteArray(), origin: "https://other.example"));

        await AssertInvalidGrantAsync(context);
    }

    /// <summary>
    /// A passkey login requires that the authenticator verified the user, for example with a PIN or a biometric.
    /// Presence alone, such as a touch, is not enough to log in without a master password.
    /// </summary>
    [Fact]
    public async Task WebAuthnGrant_UserNotVerified_IsRejected()
    {
        using var factory = new IdentityApplicationFactory();
        using var authenticator = new FakeWebAuthnAuthenticator();
        var user = await RegisterUserWithPasskeyAsync(factory, authenticator);
        var options = await GetAssertionOptionsAsync(factory);

        var context = await PostWebAuthnAsync(factory, options.Token,
            SignDeviceResponse(authenticator, options.Options, user.Id.ToByteArray(), userVerified: false));

        await AssertInvalidGrantAsync(context);
    }

    /// <summary>
    /// The signature counter of the assertion must be higher than the saved counter. A lower counter shows that
    /// someone may have copied the authenticator.
    /// </summary>
    [Fact]
    public async Task WebAuthnGrant_SignatureCounterNotIncreased_IsRejected()
    {
        using var factory = new IdentityApplicationFactory();
        using var authenticator = new FakeWebAuthnAuthenticator();
        var user = await RegisterUserWithPasskeyAsync(factory, authenticator, c => c.Counter = 5);
        Assert.Equal(0u, authenticator.SignatureCounter);

        var (token, deviceResponse) = await SignLoginAsync(factory, authenticator, user.Id);
        var context = await PostWebAuthnAsync(factory, token, deviceResponse);

        await AssertInvalidGrantAsync(context);
    }

    /// <summary>
    /// A passkey login that names no device is rejected, so no access token is ever issued without device claims.
    /// </summary>
    [Fact]
    public async Task WebAuthnGrant_WithoutDevice_IsRejected()
    {
        using var factory = new IdentityApplicationFactory();
        using var authenticator = new FakeWebAuthnAuthenticator();
        var user = await RegisterUserWithPasskeyAsync(factory, authenticator);
        var (token, deviceResponse) = await SignLoginAsync(factory, authenticator, user.Id);

        var context = await PostWebAuthnAsync(factory, token, deviceResponse, includeDevice: false);

        await AssertErrorModelAsync(context, "no device information provided", "device_error");
    }
}
