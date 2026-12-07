using Bit.Core.Enums;
using Bit.IntegrationTestCommon.Factories;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static Bit.Identity.IntegrationTest.Helpers.PasswordGrantTestHelpers;
using static Bit.Identity.IntegrationTest.Helpers.RefreshTokenGrantTestHelpers;
using static Bit.Identity.IntegrationTest.Helpers.TokenResponseAssertions;
using static Bit.Identity.IntegrationTest.Helpers.UserTestHelpers;

#nullable enable

namespace Bit.Identity.IntegrationTest.TokenEndpoint.Grants.RefreshToken;

/// <summary>
/// Integration tests for a successful <c>refresh_token</c> grant: the response body, refresh token reuse, and what a
/// refresh does not record as a login.
/// </summary>
public class RefreshTokenGrantResponseTests
{
    /// <summary>
    /// A valid refresh token gets a new access token in the default token response.
    /// </summary>
    [Fact]
    public async Task RefreshToken_Success()
    {
        using var factory = new IdentityApplicationFactory();
        var (_, _, refreshToken) = await RegisterAndLoginWithPasswordAsync(factory);

        var context = await PostRefreshTokenAsync(factory, refreshToken);

        using var body = await AssertDefaultTokenBodyAsync(context);
        AssertRefreshTokenExists(body.RootElement);
    }

    /// <summary>
    /// A refresh returns only the token fields. The account data that a login returns, such as keys, KDF settings,
    /// and decryption options, is not sent again.
    /// </summary>
    [Fact]
    public async Task RefreshToken_ReturnsOnlyTokenFields()
    {
        using var factory = new IdentityApplicationFactory();
        var (_, _, refreshToken) = await RegisterAndLoginWithPasswordAsync(factory);

        var context = await PostRefreshTokenAsync(factory, refreshToken);

        using var body = await AssertDefaultTokenBodyAsync(context);
        var fields = body.RootElement.EnumerateObject().Select(p => p.Name).Order().ToArray();
        Assert.Equal(new[] { "access_token", "expires_in", "refresh_token", "scope", "token_type" }, fields);
    }

    /// <summary>
    /// Refresh tokens are reusable: a refresh returns the refresh token that the client sent, not a new one.
    /// </summary>
    [Fact]
    public async Task RefreshToken_ReturnsSameRefreshToken()
    {
        using var factory = new IdentityApplicationFactory();
        var (_, _, refreshToken) = await RegisterAndLoginWithPasswordAsync(factory);

        var context = await PostRefreshTokenAsync(factory, refreshToken);

        using var body = await AssertDefaultTokenBodyAsync(context);
        Assert.Equal(refreshToken, AssertRefreshTokenExists(body.RootElement));
    }

    /// <summary>
    /// A refresh token stays valid after a refresh, so the client can use it again.
    /// </summary>
    [Fact]
    public async Task RefreshToken_UsedAgain_Succeeds()
    {
        using var factory = new IdentityApplicationFactory();
        var (_, _, refreshToken) = await RegisterAndLoginWithPasswordAsync(factory);

        var firstContext = await PostRefreshTokenAsync(factory, refreshToken);
        using var firstBody = await AssertDefaultTokenBodyAsync(firstContext);

        var secondContext = await PostRefreshTokenAsync(factory, refreshToken);
        using var secondBody = await AssertDefaultTokenBodyAsync(secondContext);
        Assert.Equal(refreshToken, AssertRefreshTokenExists(secondBody.RootElement));
    }

    /// <summary>
    /// A refresh renews a session; it is not a login. It logs no login event.
    /// </summary>
    [Fact]
    public async Task RefreshToken_LogsNoLoginEvent()
    {
        using var factory = new IdentityApplicationFactory();
        var (user, _, refreshToken) = await RegisterAndLoginWithPasswordAsync(factory);
        // The login's own event shows that the count finds login events.
        Assert.Equal(1, await CountUserEventsAsync(factory, user.Id, EventType.User_LoggedIn));

        var context = await PostRefreshTokenAsync(factory, refreshToken);

        using var body = await AssertDefaultTokenBodyAsync(context);
        Assert.Equal(1, await CountUserEventsAsync(factory, user.Id, EventType.User_LoggedIn));
    }

    /// <summary>
    /// A refresh renews a session; it is not a login. It does not reset the failed login count, which only a
    /// successful login resets.
    /// </summary>
    [Fact]
    public async Task RefreshToken_KeepsFailedLoginCount()
    {
        using var factory = new IdentityApplicationFactory();
        var (user, _, refreshToken) = await RegisterAndLoginWithPasswordAsync(factory);
        // A successful login resets this count to 0.
        await UpdateUserAsync(factory, user.Id, u => u.FailedLoginCount = 2);

        var context = await PostRefreshTokenAsync(factory, refreshToken);

        using var body = await AssertDefaultTokenBodyAsync(context);
        var userAfter = await factory.GetDatabaseContext().Users.AsNoTracking().SingleAsync(u => u.Id == user.Id);
        Assert.Equal(2, userAfter.FailedLoginCount);
    }
}
