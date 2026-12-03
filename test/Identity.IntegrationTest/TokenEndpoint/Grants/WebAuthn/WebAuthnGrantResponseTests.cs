using System.Text.Json;
using Bit.Core.Auth.Repositories;
using Bit.Core.Enums;
using Bit.Core.KeyManagement.Kdf;
using Bit.IntegrationTestCommon.Factories;
using Bit.Test.Common.Fakes;
using Bit.Test.Common.Helpers;
using Xunit;
using static Bit.Identity.IntegrationTest.Helpers.TokenResponseAssertions;
using static Bit.Identity.IntegrationTest.Helpers.WebAuthnGrantTestHelpers;

#nullable enable

namespace Bit.Identity.IntegrationTest.TokenEndpoint.Grants.WebAuthn;

/// <summary>
/// Integration tests for a successful <c>webauthn</c> grant: the response body, and what a passkey login records for
/// the passkey.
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
