using System.Text.Json;
using Bit.Core.Utilities;
using Bit.IntegrationTestCommon.Factories;
using Bit.Test.Common.Fakes;
using Bit.Test.Common.Helpers;
using Xunit;
using static Bit.Identity.IntegrationTest.Helpers.TokenResponseAssertions;
using static Bit.Identity.IntegrationTest.Helpers.WebAuthnGrantTestHelpers;

#nullable enable

namespace Bit.Identity.IntegrationTest.TokenEndpoint.Grants.WebAuthn;

/// <summary>
/// Integration tests for the passkey decryption option in a passkey login response. A passkey that supports the PRF
/// extension can hold an encrypted copy of the user key, so the client can unlock the vault without the master
/// password.
/// </summary>
public class WebAuthnGrantDecryptionOptionsTests
{
    private const string EncryptedUserKey = "encrypted-user-key";
    private const string EncryptedPrivateKey = "encrypted-private-key";
    private const string EncryptedPublicKey = "encrypted-public-key";

    /// <summary>
    /// A login with a passkey that holds encryption keys returns those keys, so the client can unlock the vault with
    /// the passkey.
    /// </summary>
    [Fact]
    public async Task WebAuthnGrant_PasskeyWithEncryptionKeys_ReturnsPrfOption()
    {
        using var factory = new IdentityApplicationFactory();
        using var authenticator = new FakeWebAuthnAuthenticator();
        var user = await RegisterUserWithPasskeyAsync(factory, authenticator, c =>
        {
            c.SupportsPrf = true;
            c.EncryptedUserKey = EncryptedUserKey;
            c.EncryptedPrivateKey = EncryptedPrivateKey;
            c.EncryptedPublicKey = EncryptedPublicKey;
        });
        var (token, deviceResponse) = await SignLoginAsync(factory, authenticator, user.Id);

        var context = await PostWebAuthnAsync(factory, token, deviceResponse);

        using var body = await AssertDefaultTokenBodyAsync(context);
        AssertDecryptionOptionFields(body.RootElement,
            "HasMasterPassword", "MasterPasswordUnlock", "Object", "WebAuthnPrfOption");
        var prfOption = AssertHelper.AssertJsonProperty(
            body.RootElement.GetProperty("UserDecryptionOptions"), "WebAuthnPrfOption", JsonValueKind.Object);
        Assert.Equal(EncryptedPrivateKey,
            AssertHelper.AssertJsonProperty(prfOption, "EncryptedPrivateKey", JsonValueKind.String).GetString());
        Assert.Equal(EncryptedUserKey,
            AssertHelper.AssertJsonProperty(prfOption, "EncryptedUserKey", JsonValueKind.String).GetString());
        Assert.Equal(CoreHelpers.Base64UrlEncode(authenticator.CredentialId),
            AssertHelper.AssertJsonProperty(prfOption, "CredentialId", JsonValueKind.String).GetString());
        Assert.Empty(AssertHelper.AssertJsonProperty(prfOption, "Transports", JsonValueKind.Array).EnumerateArray());
    }

    /// <summary>
    /// A login with a passkey that cannot unlock the vault returns no passkey decryption option. A passkey can unlock
    /// the vault only when it supports the PRF extension and holds all three encryption keys.
    /// </summary>
    [Theory]
    [InlineData(false, null)]
    [InlineData(true, nameof(EncryptedUserKey))]
    [InlineData(true, nameof(EncryptedPrivateKey))]
    [InlineData(true, nameof(EncryptedPublicKey))]
    public async Task WebAuthnGrant_PasskeyThatCannotUnlock_ReturnsNoPrfOption(bool supportsPrf, string? missingKey)
    {
        using var factory = new IdentityApplicationFactory();
        using var authenticator = new FakeWebAuthnAuthenticator();
        var user = await RegisterUserWithPasskeyAsync(factory, authenticator, c =>
        {
            c.SupportsPrf = supportsPrf;
            c.EncryptedUserKey = missingKey == nameof(EncryptedUserKey) ? null : EncryptedUserKey;
            c.EncryptedPrivateKey = missingKey == nameof(EncryptedPrivateKey) ? null : EncryptedPrivateKey;
            c.EncryptedPublicKey = missingKey == nameof(EncryptedPublicKey) ? null : EncryptedPublicKey;
        });
        var (token, deviceResponse) = await SignLoginAsync(factory, authenticator, user.Id);

        var context = await PostWebAuthnAsync(factory, token, deviceResponse);

        using var body = await AssertDefaultTokenBodyAsync(context);
        AssertDecryptionOptionFields(body.RootElement, "HasMasterPassword", "MasterPasswordUnlock", "Object");
    }
}
