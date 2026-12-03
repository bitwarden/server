using System.Text.Json;
using Bit.Core.Enums;
using Bit.Core.KeyManagement.Kdf;
using Bit.IntegrationTestCommon.Factories;
using Bit.Test.Common.Helpers;
using Xunit;
using static Bit.Identity.IntegrationTest.Helpers.AuthorizationCodeGrantTestHelpers;
using static Bit.Identity.IntegrationTest.Helpers.TokenResponseAssertions;

#nullable enable

namespace Bit.Identity.IntegrationTest.TokenEndpoint.Grants.AuthorizationCode;

/// <summary>
/// Integration tests for a successful <c>authorization_code</c> grant: the response body. The tests store the
/// authorization code directly instead of running the SSO login, so they cover only the token request.
/// </summary>
public class AuthorizationCodeGrantResponseTests
{
    /// <summary>
    /// An SSO login returns the tokens and the account data that the client needs to unlock the vault.
    /// </summary>
    [Fact]
    public async Task AuthorizationCodeGrant_Success_ReturnsLoginResponse()
    {
        using var factory = new IdentityApplicationFactory();
        var (user, code) = await RegisterSsoUserWithAuthorizationCodeAsync(factory);

        var context = await PostAuthorizationCodeAsync(factory, code);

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
}
