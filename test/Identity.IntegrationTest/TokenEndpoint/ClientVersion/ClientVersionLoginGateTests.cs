using System.Text.Json;
using Bit.Core;
using Bit.Core.Auth.Models.Api.Request.Accounts;
using Bit.Core.KeyManagement.Enums;
using Bit.Core.Test.Auth.AutoFixture;
using Bit.IntegrationTestCommon.Factories;
using Bit.Test.Common.AutoFixture.Attributes;
using Bit.Test.Common.Constants;
using Bitwarden.Server.Sdk.Features;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;
using static Bit.Identity.IntegrationTest.Helpers.TokenEndpointTestHelpers;

namespace Bit.Identity.IntegrationTest.TokenEndpoint.ClientVersion;

public class ClientVersionLoginGateTests : IClassFixture<IdentityApplicationFactory>
{
    private readonly IdentityApplicationFactory _factory;
    private const string DefaultEncryptedString = "2.3Uk+WNBIoU5xzmVFNcoWzz==|1MsPIYuRfdOHfu/0uY6H2Q==|/98sp4wb6pHP1VTZ9JcNCYgQjEUMFPlqJgCwRk1YXKg=";

    public ClientVersionLoginGateTests(IdentityApplicationFactory factory)
    {
        _factory = factory;
        ReinitializeDbForTests(_factory);
    }

    [Theory, BitAutoData, RegisterFinishRequestModelCustomize]
    public async Task TokenEndpoint_GrantTypePassword_V2User_OnOldClientVersion_Blocked(RegisterFinishRequestModel requestModel)
    {
        NormalizeEncryptedStrings(requestModel);
        var localFactory = new IdentityApplicationFactory
        {
            UseMockClientVersionValidator = false
        };
        var server = localFactory.Server;
        var user = await localFactory.RegisterNewIdentityFactoryUserAsync(requestModel);

        // Make user V2: set private key to COSE and add signature key pair
        var db = localFactory.GetDatabaseContext();
        var efUser = await db.Users.FirstAsync(u => u.Email == user.Email);
        efUser.PrivateKey = TestEncryptionConstants.V2PrivateKey;
        efUser.SecurityVersion = 2;
        var preExistingKeyPair = await db.UserSignatureKeyPairs.Where(x => x.UserId == efUser.Id).FirstOrDefaultAsync();
        if (preExistingKeyPair != null)
        {
            preExistingKeyPair.SignatureAlgorithm = SignatureAlgorithm.Ed25519;
            preExistingKeyPair.SigningKey = TestEncryptionConstants.V2WrappedSigningKey;
            preExistingKeyPair.VerifyingKey = TestEncryptionConstants.V2VerifyingKey;
        }
        else
        {
            db.UserSignatureKeyPairs.Add(new Bit.Infrastructure.EntityFramework.Models.UserSignatureKeyPair
            {
                Id = Core.Utilities.CoreHelpers.GenerateComb(),
                UserId = efUser.Id,
                SignatureAlgorithm = SignatureAlgorithm.Ed25519,
                SigningKey = TestEncryptionConstants.V2WrappedSigningKey,
                VerifyingKey = TestEncryptionConstants.V2VerifyingKey,
            });
        }
        await db.SaveChangesAsync();

        var context = await server.PostAsync("/connect/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                { "scope", "api offline_access" },
                { "client_id", "web" },
                { "deviceType", "2" },
                { "deviceIdentifier", IdentityApplicationFactory.DefaultDeviceIdentifier },
                { "deviceName", "firefox" },
                { "grant_type", "password" },
                { "username", user.Email },
                { "password", requestModel.MasterPasswordHash },
            }),
            http =>
            {
                http.Request.Headers.Append("Bitwarden-Client-Version", "2026.10.0");
            });

        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
        var errorBody = await Bit.Test.Common.Helpers.AssertHelper.AssertResponseTypeIs<JsonDocument>(context);
        var error = Bit.Test.Common.Helpers.AssertHelper.AssertJsonProperty(errorBody.RootElement, "ErrorModel", JsonValueKind.Object);
        var message = Bit.Test.Common.Helpers.AssertHelper.AssertJsonProperty(error, "Message", JsonValueKind.String).GetString();
        Assert.Equal("Please update your app to continue using Bitwarden", message);
    }

    [Theory, BitAutoData, RegisterFinishRequestModelCustomize]
    public async Task TokenEndpoint_GrantTypePassword_V2User_OnMinClientVersion_Succeeds(RegisterFinishRequestModel requestModel)
    {
        NormalizeEncryptedStrings(requestModel);
        var localFactory = new IdentityApplicationFactory
        {
            UseMockClientVersionValidator = false
        };
        var server = localFactory.Server;
        var user = await localFactory.RegisterNewIdentityFactoryUserAsync(requestModel);

        // Make user V2
        var db = localFactory.GetDatabaseContext();
        var efUser = await db.Users.FirstAsync(u => u.Email == user.Email);
        efUser.PrivateKey = TestEncryptionConstants.V2PrivateKey;
        efUser.SecurityVersion = 2;
        var preExistingKeyPair = await db.UserSignatureKeyPairs.Where(x => x.UserId == efUser.Id).FirstOrDefaultAsync();
        if (preExistingKeyPair != null)
        {
            preExistingKeyPair.SignatureAlgorithm = SignatureAlgorithm.Ed25519;
            preExistingKeyPair.SigningKey = TestEncryptionConstants.V2WrappedSigningKey;
            preExistingKeyPair.VerifyingKey = TestEncryptionConstants.V2VerifyingKey;
        }
        else
        {
            db.UserSignatureKeyPairs.Add(new Bit.Infrastructure.EntityFramework.Models.UserSignatureKeyPair
            {
                Id = Core.Utilities.CoreHelpers.GenerateComb(),
                UserId = efUser.Id,
                SignatureAlgorithm = SignatureAlgorithm.Ed25519,
                SigningKey = TestEncryptionConstants.V2WrappedSigningKey,
                VerifyingKey = TestEncryptionConstants.V2VerifyingKey,
            });
        }
        await db.SaveChangesAsync();

        var context = await server.PostAsync("/connect/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                { "scope", "api offline_access" },
                { "client_id", "web" },
                { "deviceType", "2" },
                { "deviceIdentifier", IdentityApplicationFactory.DefaultDeviceIdentifier },
                { "deviceName", "firefox" },
                { "grant_type", "password" },
                { "username", user.Email },
                { "password", requestModel.MasterPasswordHash },
            }),
            http =>
            {
                http.Request.Headers.Append("Bitwarden-Client-Version", "2026.10.1");
            });

        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
    }

    [Theory, RegisterFinishRequestModelCustomize]
    [BitAutoData("2.2.0", StatusCodes.Status200OK)] // First SDK release with V2 support
    [BitAutoData("2.1.0", StatusCodes.Status400BadRequest)] // Older SDK release
    public async Task TokenEndpoint_GrantTypeClientCredentials_V2User_OnSdkClient_UsesSdkMinimumVersion(
        string clientVersion, int expectedStatusCode, RegisterFinishRequestModel requestModel)
    {
        NormalizeEncryptedStrings(requestModel);
        var localFactory = new IdentityApplicationFactory
        {
            UseMockClientVersionValidator = false
        };
        localFactory.SubstituteService<IFeatureService>(featureService =>
        {
            featureService.IsEnabled(FeatureFlagKeys.SM1269_SdkClientVersionMinimum).Returns(true);
        });
        var server = localFactory.Server;
        var user = await localFactory.RegisterNewIdentityFactoryUserAsync(requestModel);
        await MakeUserV2Async(localFactory, user.Email);

        var context = await server.PostAsync("/connect/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                { "scope", "api" },
                { "client_id", $"user.{user.Id}" },
                { "client_secret", user.ApiKey },
                { "grant_type", "client_credentials" },
                { "deviceType", "21" },
                { "deviceIdentifier", IdentityApplicationFactory.DefaultDeviceIdentifier },
                { "deviceName", "sdk" },
            }),
            http =>
            {
                http.Request.Headers.Append("Device-Type", "21");
                http.Request.Headers.Append("Bitwarden-Client-Version", clientVersion);
            });

        Assert.Equal(expectedStatusCode, context.Response.StatusCode);
    }

    private static async Task MakeUserV2Async(IdentityApplicationFactory factory, string email)
    {
        var db = factory.GetDatabaseContext();
        var efUser = await db.Users.FirstAsync(u => u.Email == email);
        efUser.PrivateKey = TestEncryptionConstants.V2PrivateKey;
        efUser.SecurityVersion = 2;
        var preExistingKeyPair = await db.UserSignatureKeyPairs.Where(x => x.UserId == efUser.Id).FirstOrDefaultAsync();
        if (preExistingKeyPair != null)
        {
            preExistingKeyPair.SignatureAlgorithm = SignatureAlgorithm.Ed25519;
            preExistingKeyPair.SigningKey = TestEncryptionConstants.V2WrappedSigningKey;
            preExistingKeyPair.VerifyingKey = TestEncryptionConstants.V2VerifyingKey;
        }
        else
        {
            db.UserSignatureKeyPairs.Add(new Bit.Infrastructure.EntityFramework.Models.UserSignatureKeyPair
            {
                Id = Core.Utilities.CoreHelpers.GenerateComb(),
                UserId = efUser.Id,
                SignatureAlgorithm = SignatureAlgorithm.Ed25519,
                SigningKey = TestEncryptionConstants.V2WrappedSigningKey,
                VerifyingKey = TestEncryptionConstants.V2VerifyingKey,
            });
        }
        await db.SaveChangesAsync();
    }

    private static void NormalizeEncryptedStrings(RegisterFinishRequestModel requestModel)
    {
        var accountKeys = requestModel.UserAsymmetricKeys.AccountKeys;
        if (accountKeys == null)
        {
            return;
        }

        accountKeys.UserKeyEncryptedAccountPrivateKey = DefaultEncryptedString;
        if (accountKeys.PublicKeyEncryptionKeyPair != null)
        {
            accountKeys.PublicKeyEncryptionKeyPair.WrappedPrivateKey = DefaultEncryptedString;
        }
        if (accountKeys.SignatureKeyPair != null)
        {
            accountKeys.SignatureKeyPair.WrappedSigningKey = DefaultEncryptedString;
            accountKeys.SignatureKeyPair.SignatureAlgorithm = "ed25519";
        }
    }
}
