using Bit.Core.Enums;
using Bit.Core.Repositories;
using Bit.Identity.IntegrationTest.Helpers;
using Bit.IntegrationTestCommon.Factories;
using Xunit;
using static Bit.Identity.IntegrationTest.Helpers.TokenResponseAssertions;
using static Bit.Identity.IntegrationTest.Helpers.UserTestHelpers;

#nullable enable

namespace Bit.Identity.IntegrationTest.TokenEndpoint.LoginActivity;

/// <summary>
/// Integration tests for what a successful user login records for the user. Each test runs once for each user login
/// grant type, because each grant type can stop recording the login on its own.
/// </summary>
public class LoginActivityTests
{
    /// <summary>
    /// A login logs a login event for the user.
    /// </summary>
    [Theory]
    [InlineData("password")]
    [InlineData("authorization_code")]
    [InlineData("webauthn")]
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
    [InlineData("password")]
    [InlineData("authorization_code")]
    [InlineData("webauthn")]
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
}
