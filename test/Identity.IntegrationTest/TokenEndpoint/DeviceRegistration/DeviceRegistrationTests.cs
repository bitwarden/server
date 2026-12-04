using Bit.Core.Enums;
using Bit.Core.Repositories;
using Bit.Identity.IntegrationTest.Helpers;
using Bit.IntegrationTestCommon.Factories;
using Xunit;
using static Bit.Identity.IntegrationTest.Helpers.TokenResponseAssertions;

#nullable enable

namespace Bit.Identity.IntegrationTest.TokenEndpoint.DeviceRegistration;

/// <summary>
/// Integration tests for how a successful user login saves the device that sent the request. Each test runs once for
/// each user login grant type, because each grant type can stop saving the device on its own.
/// </summary>
public class DeviceRegistrationTests
{
    /// <summary>
    /// A login from a device that the user has not used before saves the device to the user.
    /// </summary>
    [Theory]
    [InlineData("password")]
    [InlineData("authorization_code")]
    [InlineData("webauthn")]
    public async Task Login_NewDevice_IsSavedToUser(string grantType)
    {
        using var factory = new IdentityApplicationFactory();
        using var grant = new UserLoginGrant(grantType);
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
    [InlineData("authorization_code")]
    [InlineData("webauthn")]
    public async Task Login_KnownDevice_IsNotSavedAgain(string grantType)
    {
        using var factory = new IdentityApplicationFactory();
        using var grant = new UserLoginGrant(grantType);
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
