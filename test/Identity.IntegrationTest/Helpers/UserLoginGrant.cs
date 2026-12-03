using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.IntegrationTestCommon.Factories;
using static Bit.Identity.IntegrationTest.Helpers.PasswordGrantTestHelpers;

#nullable enable

namespace Bit.Identity.IntegrationTest.Helpers;

/// <summary>
/// Logs in the default user with one user login grant type. A test of a login rule that every user login grant type
/// shares takes the grant type as a theory parameter, so that the test runs once for each grant type. Create one
/// instance for each test.
/// </summary>
public sealed class UserLoginGrant(string grantType)
{
    /// <summary>
    /// Registers the default user and everything that the grant type needs to log in that user.
    /// </summary>
    public async Task<User> RegisterUserAsync(IdentityApplicationFactory factory)
    {
        return grantType switch
        {
            "password" => await PasswordGrantTestHelpers.RegisterUserAsync(factory),
            _ => throw UnknownGrantType(),
        };
    }

    /// <summary>
    /// Sends a login request of the grant type for the user. Each call sends a new request.
    /// </summary>
    public async Task<HttpContext> PostLoginAsync(
        IdentityApplicationFactory factory,
        User user,
        string deviceIdentifier = IdentityApplicationFactory.DefaultDeviceIdentifier,
        DeviceType deviceType = DefaultDeviceType,
        string deviceName = DefaultDeviceName)
    {
        return grantType switch
        {
            "password" => await factory.ContextFromPasswordAsync(user.Email, DefaultPassword,
                deviceIdentifier: deviceIdentifier, deviceType: deviceType, deviceName: deviceName),
            _ => throw UnknownGrantType(),
        };
    }

    private ArgumentOutOfRangeException UnknownGrantType() =>
        new(nameof(grantType), grantType, "Not a user login grant type.");
}
