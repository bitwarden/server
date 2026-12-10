using System.Text.Json;
using Bit.Core;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models.Api.Request.Accounts;
using Bit.Core.Auth.Models.Data;
using Bit.Core.Auth.Repositories;
using Bit.Core.Auth.Utilities;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.KeyManagement.Kdf;
using Bit.Core.Repositories;
using Bit.Core.Utilities;
using Bit.Identity.IdentityServer;
using Bit.Identity.IdentityServer.RequestValidators;
using Bit.IntegrationTestCommon.Factories;
using Bit.Test.Common.Constants;
using Bit.Test.Common.Helpers;
using Bitwarden.Server.Sdk.Features;
using NSubstitute;
using Xunit;
using static Bit.Identity.IntegrationTest.Helpers.TokenEndpointTestHelpers;

#nullable enable

namespace Bit.Identity.IntegrationTest.TokenEndpoint.Grants.ClientCredentials;

/// <summary>
/// End-to-end checks of the decryption options a user API key login returns behind
/// <see cref="FeatureFlagKeys.SM1269_ApiKeyDecryptionOptions"/>: Key Connector users get their Key Connector option, and
/// device-encrypted keys are never released without an SSO login.
/// </summary>
public class ClientCredentialsGrantUserApiKeyDecryptionOptionTests
{
    private const string KeyConnectorUrl = "https://key-connector.example.com";
    private const string DeviceIdentifier = "a7ed5b6e-4f69-4a5e-9a4c-7a2c3a1f2d11";

    [Fact]
    public async Task TokenEndpoint_TrustedDeviceOrganization_OwnTrustedDevice_ReturnsNoTrustedDeviceOption()
    {
        var (factory, user) = await CreateFactoryAsync(flagEnabled: true, MemberDecryptionType.TrustedDeviceEncryption);
        var device = await CreateTrustedDeviceAsync(factory, user.Id, DeviceIdentifier);
        Assert.True(device.IsTrusted());

        using var body = await PostUserApiKeyLoginAsync(factory, user, DeviceIdentifier);

        var options = GetUserDecryptionOptions(body);
        Assert.False(options.TryGetProperty("TrustedDeviceOption", out _));
        Assert.DoesNotContain("\"EncryptedUserKey\"", body.RootElement.GetRawText());
    }

    /// <summary>
    /// A Key Connector user without a master password on a trusted device would otherwise get the trusted device
    /// offboarding option, which carries the device-encrypted keys.
    /// </summary>
    [Fact]
    public async Task TokenEndpoint_KeyConnectorOrganization_KeyConnectorUserOnTrustedDevice_ReturnsNoTrustedDeviceOption()
    {
        var (factory, user) = await CreateFactoryAsync(flagEnabled: true, MemberDecryptionType.KeyConnector,
            usesKeyConnector: true);
        var device = await CreateTrustedDeviceAsync(factory, user.Id, DeviceIdentifier);
        Assert.True(device.IsTrusted());

        using var body = await PostUserApiKeyLoginAsync(factory, user, DeviceIdentifier);

        var options = GetUserDecryptionOptions(body);
        AssertHelper.AssertJsonProperty(options, "KeyConnectorOption", JsonValueKind.Object);
        Assert.False(options.TryGetProperty("TrustedDeviceOption", out _));
        Assert.DoesNotContain("\"EncryptedUserKey\"", body.RootElement.GetRawText());
    }

    [Fact]
    public async Task TokenEndpoint_KeyConnectorOrganization_KeyConnectorUser_ReturnsKeyConnectorOption()
    {
        var (factory, user) = await CreateFactoryAsync(flagEnabled: true, MemberDecryptionType.KeyConnector,
            usesKeyConnector: true);

        using var body = await PostUserApiKeyLoginAsync(factory, user, DeviceIdentifier);

        var options = GetUserDecryptionOptions(body);
        var keyConnectorOption = AssertHelper.AssertJsonProperty(options, "KeyConnectorOption", JsonValueKind.Object);
        Assert.Equal(KeyConnectorUrl,
            AssertHelper.AssertJsonProperty(keyConnectorOption, "KeyConnectorUrl", JsonValueKind.String).GetString());
        AssertHelper.AssertJsonProperty(body.RootElement, "ApiUseKeyConnector", JsonValueKind.True);
    }

    [Fact]
    public async Task TokenEndpoint_KeyConnectorOrganization_MasterPasswordUser_ReturnsNoKeyConnectorOption()
    {
        var (factory, user) = await CreateFactoryAsync(flagEnabled: true, MemberDecryptionType.KeyConnector);

        using var body = await PostUserApiKeyLoginAsync(factory, user, DeviceIdentifier);

        var options = GetUserDecryptionOptions(body);
        Assert.False(options.TryGetProperty("KeyConnectorOption", out _));
    }

    [Fact]
    public async Task TokenEndpoint_FlagDisabled_ReturnsNoKeyConnectorOption()
    {
        var (factory, user) = await CreateFactoryAsync(flagEnabled: false, MemberDecryptionType.KeyConnector,
            usesKeyConnector: true);

        using var body = await PostUserApiKeyLoginAsync(factory, user, DeviceIdentifier);

        var options = GetUserDecryptionOptions(body);
        Assert.False(options.TryGetProperty("KeyConnectorOption", out _));
        // Without the flag, Key Connector users still only get the pre-existing hint.
        AssertHelper.AssertJsonProperty(body.RootElement, "ApiUseKeyConnector", JsonValueKind.True);
    }

    /// <summary>
    /// An SSO login is allowed for an Accepted member before confirmation, and the decryption options here mirror
    /// what that SSO login would return.
    /// </summary>
    [Fact]
    public async Task TokenEndpoint_AcceptedNotConfirmedMember_ReturnsKeyConnectorOption()
    {
        var (factory, user) = await CreateFactoryAsync(flagEnabled: true, MemberDecryptionType.KeyConnector,
            usesKeyConnector: true, status: OrganizationUserStatusType.Accepted);

        using var body = await PostUserApiKeyLoginAsync(factory, user, DeviceIdentifier);

        var options = GetUserDecryptionOptions(body);
        AssertHelper.AssertJsonProperty(options, "KeyConnectorOption", JsonValueKind.Object);
    }

    [Fact]
    public async Task TokenEndpoint_InvitedMember_ReturnsNoKeyConnectorOption()
    {
        var (factory, user) = await CreateFactoryAsync(flagEnabled: true, MemberDecryptionType.KeyConnector,
            usesKeyConnector: true, status: OrganizationUserStatusType.Invited);

        using var body = await PostUserApiKeyLoginAsync(factory, user, DeviceIdentifier);

        var options = GetUserDecryptionOptions(body);
        Assert.False(options.TryGetProperty("KeyConnectorOption", out _));
    }

    private static async Task<(IdentityApplicationFactory Factory, User User)> CreateFactoryAsync(
        bool flagEnabled,
        MemberDecryptionType memberDecryptionType,
        bool usesKeyConnector = false,
        OrganizationUserStatusType status = OrganizationUserStatusType.Confirmed)
    {
        var factory = new IdentityApplicationFactory();
        factory.SubstituteService<IFeatureService>(featureService =>
        {
            featureService.IsEnabled(FeatureFlagKeys.SM1269_ApiKeyDecryptionOptions).Returns(flagEnabled);
        });
        // Bypass client version gating to isolate decryption option behavior
        factory.SubstituteService<IClientVersionValidator>(validator =>
        {
            validator.Validate(Arg.Any<User>(), Arg.Any<CustomValidatorRequestContext>()).Returns(true);
        });

        var user = await RegisterUserAsync(factory, $"api-key+{Guid.NewGuid()}@example.com");
        if (usesKeyConnector)
        {
            user.UsesKeyConnector = true;
            user.MasterPassword = null;
            await factory.Services.GetRequiredService<IUserRepository>().ReplaceAsync(user);
        }

        var organization = await factory.Services.GetRequiredService<IOrganizationRepository>().CreateAsync(
            new Organization
            {
                Name = "Test Org",
                BillingEmail = "billing@example.com",
                Plan = "Enterprise",
                UsePolicies = true,
                UseSso = true,
            });

        var organizationUser = status switch
        {
            OrganizationUserStatusType.Confirmed =>
                OrganizationUser.CreateConfirmed(organization.Id, user.Id, "test-key", OrganizationUserType.User),
            OrganizationUserStatusType.Accepted =>
                OrganizationUser.CreateAccepted(organization.Id, user.Id, OrganizationUserType.User),
            _ => OrganizationUser.CreateInvited(organization.Id, user.Email, OrganizationUserType.User),
        };
        await factory.Services.GetRequiredService<IOrganizationUserRepository>().CreateAsync(organizationUser);

        await factory.Services.GetRequiredService<ISsoConfigRepository>().CreateAsync(new SsoConfig
        {
            OrganizationId = organization.Id,
            Enabled = true,
            Data = JsonSerializer.Serialize(new SsoConfigurationData
            {
                MemberDecryptionType = memberDecryptionType,
                KeyConnectorUrl = memberDecryptionType == MemberDecryptionType.KeyConnector ? KeyConnectorUrl : null,
            }, JsonHelpers.CamelCase),
        });

        return (factory, user);
    }

    private static async Task<User> RegisterUserAsync(IdentityApplicationFactory factory, string email)
    {
        return await factory.RegisterNewIdentityFactoryUserAsync(new RegisterFinishRequestModel
        {
            Email = email,
            MasterPasswordHash = "masterPasswordHash",
            Kdf = KdfType.PBKDF2_SHA256,
            KdfIterations = KdfConstants.PBKDF2_ITERATIONS.Default,
            UserAsymmetricKeys = TEST_ACCOUNT_KEYS,
            UserSymmetricKey = TestEncryptionConstants.AES256_CBC_HMAC_Encstring,
        });
    }

    private static async Task<Device> CreateTrustedDeviceAsync(IdentityApplicationFactory factory, Guid userId,
        string identifier)
    {
        return await factory.Services.GetRequiredService<IDeviceRepository>().CreateAsync(new Device
        {
            Type = DeviceType.SDK,
            Identifier = identifier,
            Name = "SDK",
            UserId = userId,
            EncryptedUserKey = TestEncryptionConstants.AES256_CBC_HMAC_Encstring,
            EncryptedPublicKey = TestEncryptionConstants.AES256_CBC_HMAC_Encstring,
            EncryptedPrivateKey = TestEncryptionConstants.AES256_CBC_HMAC_Encstring,
        });
    }

    private static async Task<JsonDocument> PostUserApiKeyLoginAsync(IdentityApplicationFactory factory, User user,
        string deviceIdentifier)
    {
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            { "grant_type", "client_credentials" },
            { "client_id", $"user.{user.Id}" },
            { "client_secret", user.ApiKey },
            { "scope", "api" },
            { "DeviceIdentifier", deviceIdentifier },
            { "DeviceType", DeviceTypeAsString(DeviceType.SDK) },
            { "DeviceName", "sdk" },
        });
        var context = await factory.Server.PostAsync("/connect/token", content);

        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        var body = await AssertHelper.AssertResponseTypeIs<JsonDocument>(context);
        AssertHelper.AssertJsonProperty(body.RootElement, "access_token", JsonValueKind.String);
        return body;
    }

    private static JsonElement GetUserDecryptionOptions(JsonDocument body) =>
        AssertHelper.AssertJsonProperty(body.RootElement, "UserDecryptionOptions", JsonValueKind.Object);
}
