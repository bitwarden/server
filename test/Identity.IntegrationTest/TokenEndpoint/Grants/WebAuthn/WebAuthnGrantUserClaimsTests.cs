using System.Text.Json;
using Bit.Core.Auth.Identity;
using Bit.IntegrationTestCommon.Factories;
using Bit.Test.Common.Fakes;
using Duende.IdentityModel;
using Xunit;
using static Bit.Identity.IntegrationTest.Helpers.AccessTokenAssertions;
using static Bit.Identity.IntegrationTest.Helpers.PasswordGrantTestHelpers;
using static Bit.Identity.IntegrationTest.Helpers.RefreshTokenGrantTestHelpers;
using static Bit.Identity.IntegrationTest.Helpers.TokenResponseAssertions;
using static Bit.Identity.IntegrationTest.Helpers.WebAuthnGrantTestHelpers;

#nullable enable

namespace Bit.Identity.IntegrationTest.TokenEndpoint.Grants.WebAuthn;

/// <summary>
/// Integration tests for the claims on the access token that a passkey login issues.
/// </summary>
public class WebAuthnGrantUserClaimsTests
{
    /// <summary>
    /// The access token carries the account claims of the user as stored in the database, the login method, and
    /// Bitwarden as the identity provider.
    /// </summary>
    [Fact]
    public async Task WebAuthnGrant_AccessTokenHasUserClaims()
    {
        using var factory = new IdentityApplicationFactory();
        using var authenticator = new FakeWebAuthnAuthenticator();
        var user = await RegisterUserWithPasskeyAsync(factory, authenticator);
        var (token, deviceResponse) = await SignLoginAsync(factory, authenticator, user.Id);

        var context = await PostWebAuthnAsync(factory, token, deviceResponse);

        using var body = await AssertDefaultTokenBodyAsync(context);
        var claims = ReadPayload(AssertAccessTokenExists(body.RootElement));
        Assert.Equal(user.Id.ToString(), claims.GetProperty(JwtClaimTypes.Subject).GetString());
        Assert.Equal(user.Email, claims.GetProperty(JwtClaimTypes.Email).GetString());
        Assert.Equal(user.SecurityStamp, claims.GetProperty(Claims.SecurityStamp).GetString());
        Assert.False(claims.GetProperty(Claims.Premium).GetBoolean());
        var authenticationMethods = claims.GetProperty(JwtClaimTypes.AuthenticationMethod);
        Assert.Equal(JsonValueKind.Array, authenticationMethods.ValueKind);
        Assert.Equal(new[] { "Application" }, authenticationMethods.EnumerateArray().Select(e => e.GetString()));
        Assert.Equal("bitwarden", claims.GetProperty(JwtClaimTypes.IdentityProvider).GetString());
    }

    /// <summary>
    /// The login access token names the device the user logged in on, and a refreshed access token keeps it. API
    /// endpoints read the requesting device from these claims.
    /// </summary>
    [Fact]
    public async Task WebAuthnGrant_DeviceClaims_PersistThroughRefresh()
    {
        using var factory = new IdentityApplicationFactory();
        using var authenticator = new FakeWebAuthnAuthenticator();
        var user = await RegisterUserWithPasskeyAsync(factory, authenticator);
        var (token, deviceResponse) = await SignLoginAsync(factory, authenticator, user.Id);
        var loginContext = await PostWebAuthnAsync(factory, token, deviceResponse);
        using var loginBody = await AssertDefaultTokenBodyAsync(loginContext);
        AssertDeviceClaims(AssertAccessTokenExists(loginBody.RootElement),
            IdentityApplicationFactory.DefaultDeviceIdentifier, DefaultDeviceType);

        var refreshContext = await PostRefreshTokenAsync(factory, AssertRefreshTokenExists(loginBody.RootElement));

        using var refreshBody = await AssertDefaultTokenBodyAsync(refreshContext);
        AssertDeviceClaims(AssertAccessTokenExists(refreshBody.RootElement),
            IdentityApplicationFactory.DefaultDeviceIdentifier, DefaultDeviceType);
    }
}
