using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.IntegrationTestCommon;
using Bit.IntegrationTestCommon.Factories;
using Bit.Test.Common.Fakes;
using Xunit;
using static Bit.Identity.IntegrationTest.Helpers.AuthorizationCodeGrantTestHelpers;
using static Bit.Identity.IntegrationTest.Helpers.PasswordGrantTestHelpers;
using static Bit.Identity.IntegrationTest.Helpers.WebAuthnGrantTestHelpers;

#nullable enable

namespace Bit.Identity.IntegrationTest.Helpers;

/// <summary>
/// Logs in the default user with one user login grant type. A test of a login rule that every user login grant type
/// shares reads its cases from <see cref="All"/>, so that the test runs once for each grant type. Create and dispose
/// one instance for each test.
/// </summary>
public sealed class UserLoginGrant(string grantType) : IDisposable
{
    private Guid _ssoOrganizationId;
    private FakeWebAuthnAuthenticator? _authenticator;

    /// <summary>
    /// The grant types that run the user login pipeline and that this class can log in with.
    /// </summary>
    public static readonly string[] GrantTypes = ["password", "authorization_code", "webauthn"];

    /// <summary>
    /// The grant types that run the user login pipeline but that this class cannot log in with yet, each with the
    /// reason. A grant type moves to <see cref="GrantTypes"/> when this class gets its login setup.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> Pending = new Dictionary<string, string>
    {
        ["client_credentials"] = "The user API key login setup is not in this class yet.",
    };

    /// <summary>
    /// The cases of a shared login test: one for each grant type in <see cref="GrantTypes"/>.
    /// </summary>
    public static TheoryData<string> All() => From(GrantTypes);

    /// <summary>
    /// The cases of a shared login test for a rule that does not apply to some grant types: one for each grant type in
    /// <see cref="GrantTypes"/> except the exempt ones. Test each exemption in the rule folder too.
    /// </summary>
    /// <param name="exemptGrantTypes">
    /// Grant types that run the user login pipeline. A name that is in neither <see cref="GrantTypes"/> nor
    /// <see cref="Pending"/> throws, so that a misspelled name cannot exempt nothing.
    /// </param>
    public static TheoryData<string> AllExcept(params string[] exemptGrantTypes)
    {
        var unknown = exemptGrantTypes.Except(GrantTypes.Concat(Pending.Keys)).ToList();
        if (unknown.Count > 0)
        {
            throw new ArgumentException(
                $"Not a user login grant type: {string.Join(", ", unknown)}.", nameof(exemptGrantTypes));
        }

        return From(GrantTypes.Except(exemptGrantTypes));
    }

    private static TheoryData<string> From(IEnumerable<string> grantTypes)
    {
        var cases = new TheoryData<string>();
        foreach (var type in grantTypes)
        {
            cases.Add(type);
        }

        return cases;
    }

    /// <summary>
    /// Registers the default user and everything that the grant type needs to log in that user.
    /// </summary>
    public async Task<User> RegisterUserAsync(IdentityApplicationFactory factory)
    {
        return grantType switch
        {
            "password" => await PasswordGrantTestHelpers.RegisterUserAsync(factory),
            "authorization_code" => await RegisterUserForSsoLoginAsync(factory),
            "webauthn" => await RegisterUserWithPasskeyAsync(factory, _authenticator = new FakeWebAuthnAuthenticator()),
            _ => throw UnknownGrantType(),
        };
    }

    private async Task<User> RegisterUserForSsoLoginAsync(IdentityApplicationFactory factory)
    {
        (var user, _ssoOrganizationId) = await AuthorizationCodeGrantTestHelpers.RegisterSsoUserAsync(factory);
        return user;
    }

    /// <summary>
    /// Sends a login request of the grant type for the user. Each call creates a new single-use credential, such as an
    /// authorization code or a signed passkey assertion, when the grant type needs one.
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
            "authorization_code" => await PostAuthorizationCodeAsync(factory,
                await factory.StoreSsoAuthorizationCodeAsync(user.Id, user.Email, _ssoOrganizationId,
                    DefaultCodeVerifier),
                deviceIdentifier: deviceIdentifier, deviceType: deviceType, deviceName: deviceName),
            "webauthn" => await PostPasskeyLoginAsync(factory, user, deviceIdentifier, deviceType, deviceName),
            _ => throw UnknownGrantType(),
        };
    }

    public void Dispose() => _authenticator?.Dispose();

    private async Task<HttpContext> PostPasskeyLoginAsync(IdentityApplicationFactory factory, User user,
        string deviceIdentifier, DeviceType deviceType, string deviceName)
    {
        var (token, deviceResponse) = await SignLoginAsync(factory, _authenticator!, user.Id);
        return await PostWebAuthnAsync(factory, token, deviceResponse,
            deviceIdentifier: deviceIdentifier, deviceType: deviceType, deviceName: deviceName);
    }

    private ArgumentOutOfRangeException UnknownGrantType() =>
        new(nameof(grantType), grantType, "Not a user login grant type.");
}
