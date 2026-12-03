using Bit.Core.Enums;
using Bit.Core.Repositories;
using Bit.Identity.IntegrationTest.Helpers;
using Bit.IntegrationTestCommon.Factories;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static Bit.Identity.IntegrationTest.Helpers.PasswordGrantTestHelpers;
using static Bit.Identity.IntegrationTest.Helpers.RefreshTokenGrantTestHelpers;
using static Bit.Identity.IntegrationTest.Helpers.TokenResponseAssertions;
using static Bit.Identity.IntegrationTest.Helpers.UserTestHelpers;

#nullable enable

namespace Bit.Identity.IntegrationTest.TokenEndpoint.LoginActivity;

/// <summary>
/// Integration tests for what a successful user login records for the user. Each test runs once for each user login
/// grant type, because each grant type can stop recording the login on its own. A refresh renews a session and is
/// not a login, so it records nothing.
/// </summary>
public class LoginActivityTests
{
    /// <summary>
    /// A login logs a login event for the user.
    /// </summary>
    [Theory]
    [MemberData(nameof(UserLoginGrant.All), MemberType = typeof(UserLoginGrant))]
    public async Task Login_LogsLoginEvent(string grantType)
    {
        using var factory = new IdentityApplicationFactory();
        using var grant = new UserLoginGrant(grantType);
        var user = await grant.RegisterUserAsync(factory);
        Assert.Equal(0, await CountUserEventsAsync(factory, user.Id, EventType.User_LoggedIn));

        var context = await grant.PostLoginAsync(factory, user);

        using var body = await AssertDefaultTokenBodyAsync(context);
        Assert.Equal(1, await CountUserEventsAsync(factory, user.Id, EventType.User_LoggedIn));
    }

    /// <summary>
    /// A login resets the failed login count of the user to 0.
    /// </summary>
    [Theory]
    [MemberData(nameof(UserLoginGrant.All), MemberType = typeof(UserLoginGrant))]
    public async Task Login_ResetsFailedLoginCount(string grantType)
    {
        using var factory = new IdentityApplicationFactory();
        using var grant = new UserLoginGrant(grantType);
        var user = await grant.RegisterUserAsync(factory);
        await UpdateUserAsync(factory, user.Id, u => u.FailedLoginCount = 2);

        var context = await grant.PostLoginAsync(factory, user);

        using var body = await AssertDefaultTokenBodyAsync(context);
        var userAfter = await factory.Services.GetRequiredService<IUserRepository>().GetByIdAsync(user.Id);
        Assert.Equal(0, userAfter!.FailedLoginCount);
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
