using System.Text.Json;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.Models.Data.Organizations.Policies;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Enums;
using Bit.Core.Repositories;
using Bit.Identity.IntegrationTest.Helpers;
using Bit.IntegrationTestCommon.Factories;
using Bit.Test.Common.Helpers;
using Xunit;
using static Bit.Identity.IntegrationTest.Helpers.OrganizationTestHelpers;
using static Bit.Identity.IntegrationTest.Helpers.TokenResponseAssertions;
using static Bit.Identity.IntegrationTest.Helpers.UserTestHelpers;

#nullable enable

namespace Bit.Identity.IntegrationTest.TokenEndpoint.UserLogin;

/// <summary>
/// Integration tests for what every successful user login does, whatever the grant type: the account data in the
/// response, and what the login records for the user. Each test runs once for each user login grant type, because
/// each grant type can stop doing one of these steps on its own.
/// </summary>
public class UserLoginSuccessTests
{
    /// <summary>
    /// A login tells the client when the user must change the master password.
    /// </summary>
    [Theory]
    [InlineData("password")]
    public async Task UserLogin_ForcePasswordReset_IsReturned(string grantType)
    {
        using var factory = new IdentityApplicationFactory();
        var grant = new UserLoginGrant(grantType);
        var user = await grant.RegisterUserAsync(factory);
        Assert.False(user.ForcePasswordReset);
        await UpdateUserAsync(factory, user.Id, u => u.ForcePasswordReset = true);

        var context = await grant.PostLoginAsync(factory, user);

        using var body = await AssertDefaultTokenBodyAsync(context);
        AssertHelper.AssertJsonProperty(body.RootElement, "ForcePasswordReset", JsonValueKind.True);
    }

    /// <summary>
    /// A login returns the KDF settings of the user, so the client can derive the master key.
    /// </summary>
    [Theory]
    [InlineData("password")]
    public async Task UserLogin_ReturnsUserKdfSettings(string grantType)
    {
        using var factory = new IdentityApplicationFactory();
        var grant = new UserLoginGrant(grantType);
        var user = await grant.RegisterUserAsync(factory);
        Assert.Equal(KdfType.PBKDF2_SHA256, user.Kdf);
        await UpdateUserAsync(factory, user.Id, u =>
        {
            u.Kdf = KdfType.Argon2id;
            u.KdfIterations = 3;
            u.KdfMemory = 64;
            u.KdfParallelism = 4;
        });

        var context = await grant.PostLoginAsync(factory, user);

        using var body = await AssertDefaultTokenBodyAsync(context);
        var root = body.RootElement;
        Assert.Equal((int)KdfType.Argon2id,
            AssertHelper.AssertJsonProperty(root, "Kdf", JsonValueKind.Number).GetInt32());
        Assert.Equal(3, AssertHelper.AssertJsonProperty(root, "KdfIterations", JsonValueKind.Number).GetInt32());
        Assert.Equal(64, AssertHelper.AssertJsonProperty(root, "KdfMemory", JsonValueKind.Number).GetInt32());
        Assert.Equal(4, AssertHelper.AssertJsonProperty(root, "KdfParallelism", JsonValueKind.Number).GetInt32());
    }

    /// <summary>
    /// A login returns the master password policy of the organizations of the user, so the client can require a
    /// master password change at login.
    /// </summary>
    [Theory]
    [InlineData("password")]
    public async Task UserLogin_ReturnsOrganizationMasterPasswordPolicy(string grantType)
    {
        using var factory = new IdentityApplicationFactory();
        var grant = new UserLoginGrant(grantType);
        var user = await grant.RegisterUserAsync(factory);
        var membership = await CreateOrganizationWithConfirmedMemberAsync(factory, user.Id, OrganizationUserType.User);
        var policy = new Policy
        {
            OrganizationId = membership.OrganizationId,
            Type = PolicyType.MasterPassword,
            Enabled = true,
        };
        policy.SetDataModel(new MasterPasswordPolicyData { MinLength = 20, EnforceOnLogin = true });
        await factory.Services.GetRequiredService<IPolicyRepository>().CreateAsync(policy);

        var context = await grant.PostLoginAsync(factory, user);

        using var body = await AssertDefaultTokenBodyAsync(context);
        var masterPasswordPolicy =
            AssertHelper.AssertJsonProperty(body.RootElement, "MasterPasswordPolicy", JsonValueKind.Object);
        Assert.Equal(20,
            AssertHelper.AssertJsonProperty(masterPasswordPolicy, "MinLength", JsonValueKind.Number).GetInt32());
        AssertHelper.AssertJsonProperty(masterPasswordPolicy, "EnforceOnLogin", JsonValueKind.True);
    }

    /// <summary>
    /// A login of a user that no master password policy applies to returns a master password policy with no
    /// requirements, so the client does not require a master password change at login. The response leaves out
    /// requirements that have no value.
    /// </summary>
    [Theory]
    [InlineData("password")]
    public async Task UserLogin_NoMasterPasswordPolicy_ReturnsPolicyWithoutRequirements(string grantType)
    {
        using var factory = new IdentityApplicationFactory();
        var grant = new UserLoginGrant(grantType);
        var user = await grant.RegisterUserAsync(factory);

        var context = await grant.PostLoginAsync(factory, user);

        using var body = await AssertDefaultTokenBodyAsync(context);
        var masterPasswordPolicy =
            AssertHelper.AssertJsonProperty(body.RootElement, "MasterPasswordPolicy", JsonValueKind.Object);
        Assert.Equal("masterPasswordPolicy",
            AssertHelper.AssertJsonProperty(masterPasswordPolicy, "Object", JsonValueKind.String).GetString());
        Assert.Equal(["Object"], masterPasswordPolicy.EnumerateObject().Select(p => p.Name));
    }

    /// <summary>
    /// A login logs a login event for the user.
    /// </summary>
    [Theory]
    [InlineData("password")]
    public async Task UserLogin_LogsLoginEvent(string grantType)
    {
        using var factory = new IdentityApplicationFactory();
        var grant = new UserLoginGrant(grantType);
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
    public async Task UserLogin_ResetsFailedLoginCount(string grantType)
    {
        using var factory = new IdentityApplicationFactory();
        var grant = new UserLoginGrant(grantType);
        var user = await grant.RegisterUserAsync(factory);
        await UpdateUserAsync(factory, user.Id, u => u.FailedLoginCount = 2);

        var context = await grant.PostLoginAsync(factory, user);

        using var body = await AssertDefaultTokenBodyAsync(context);
        var userAfter = await factory.Services.GetRequiredService<IUserRepository>().GetByIdAsync(user.Id);
        Assert.Equal(0, userAfter!.FailedLoginCount);
    }

    /// <summary>
    /// A login from a device that the user has not used before saves the device to the user.
    /// </summary>
    [Theory]
    [InlineData("password")]
    public async Task UserLogin_NewDevice_IsSavedToUser(string grantType)
    {
        using var factory = new IdentityApplicationFactory();
        var grant = new UserLoginGrant(grantType);
        var user = await grant.RegisterUserAsync(factory);
        var deviceRepository = factory.Services.GetRequiredService<IDeviceRepository>();
        Assert.Empty(await deviceRepository.GetManyByUserIdAsync(user.Id));

        var context = await grant.PostLoginAsync(factory, user,
            deviceIdentifier: "new-device-identifier", deviceType: DeviceType.Android, deviceName: "android");

        using var body = await AssertDefaultTokenBodyAsync(context);
        var device = Assert.Single(await deviceRepository.GetManyByUserIdAsync(user.Id));
        Assert.Equal("new-device-identifier", device.Identifier);
        Assert.Equal(DeviceType.Android, device.Type);
        Assert.Equal("android", device.Name);
    }

    /// <summary>
    /// A login from a device that the user has used before does not save the device again.
    /// </summary>
    [Theory]
    [InlineData("password")]
    public async Task UserLogin_KnownDevice_IsNotSavedAgain(string grantType)
    {
        using var factory = new IdentityApplicationFactory();
        var grant = new UserLoginGrant(grantType);
        var user = await grant.RegisterUserAsync(factory);
        var deviceRepository = factory.Services.GetRequiredService<IDeviceRepository>();
        var firstContext = await grant.PostLoginAsync(factory, user);
        using var firstBody = await AssertDefaultTokenBodyAsync(firstContext);
        var device = Assert.Single(await deviceRepository.GetManyByUserIdAsync(user.Id));

        var secondContext = await grant.PostLoginAsync(factory, user);

        using var secondBody = await AssertDefaultTokenBodyAsync(secondContext);
        Assert.Equal(device.Id, Assert.Single(await deviceRepository.GetManyByUserIdAsync(user.Id)).Id);
    }
}
