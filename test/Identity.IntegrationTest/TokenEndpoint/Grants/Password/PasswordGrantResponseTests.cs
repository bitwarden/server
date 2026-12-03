using System.Text.Json;
using Bit.Core.Auth.Models.Api.Request.Accounts;
using Bit.Core.Enums;
using Bit.Core.KeyManagement.Kdf;
using Bit.Core.Test.Auth.AutoFixture;
using Bit.IntegrationTestCommon.Factories;
using Bit.Test.Common.AutoFixture.Attributes;
using Bit.Test.Common.Helpers;
using Xunit;
using static Bit.Identity.IntegrationTest.Helpers.PasswordGrantTestHelpers;
using static Bit.Identity.IntegrationTest.Helpers.TokenEndpointTestHelpers;
using static Bit.Identity.IntegrationTest.Helpers.TokenResponseAssertions;

namespace Bit.Identity.IntegrationTest.TokenEndpoint.Grants.Password;

/// <summary>
/// Integration tests for a successful <c>password</c> grant: the response body and the access token lifetime.
/// </summary>
[SutProviderCustomize]
public class PasswordGrantResponseTests
{
    [Theory, BitAutoData, RegisterFinishRequestModelCustomize]
    public async Task TokenEndpoint_GrantTypePassword_Success(RegisterFinishRequestModel requestModel)
    {
        requestModel.UserAsymmetricKeys = TEST_ACCOUNT_KEYS;
        using var localFactory = new IdentityApplicationFactory();
        var user = await localFactory.RegisterNewIdentityFactoryUserAsync(requestModel);

        var context = await PostLoginAsync(localFactory.Server, user, requestModel.MasterPasswordHash);

        using var body = await AssertDefaultTokenBodyAsync(context);
        var root = body.RootElement;
        var expectedFields = new[]
        {
            "access_token", "expires_in", "refresh_token", "scope", "token_type", "AccountKeys",
            "ForcePasswordReset", "Kdf", "KdfIterations", "KdfMemory", "KdfParallelism", "Key",
            "MasterPasswordPolicy", "PrivateKey", "UserDecryptionOptions",
        };
        Assert.Equal(expectedFields.Order(StringComparer.Ordinal),
            root.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal));
        AssertRefreshTokenExists(root);
        AssertHelper.AssertJsonProperty(root, "ForcePasswordReset", JsonValueKind.False);
        var kdf = AssertHelper.AssertJsonProperty(root, "Kdf", JsonValueKind.Number).GetInt32();
        Assert.Equal((int)KdfType.PBKDF2_SHA256, kdf);
        var kdfIterations = AssertHelper.AssertJsonProperty(root, "KdfIterations", JsonValueKind.Number).GetInt32();
        Assert.Equal(KdfConstants.PBKDF2_ITERATIONS.Default, kdfIterations);
        AssertMasterPasswordDecryptionOptions(root,
            expectedKdfType: KdfType.PBKDF2_SHA256,
            expectedKdfIterations: KdfConstants.PBKDF2_ITERATIONS.Default,
            expectedMasterKeyEncryptedUserKey: requestModel.UserSymmetricKey!,
            expectedSalt: requestModel.Email);
        AssertDecryptionOptionFields(root, "HasMasterPassword", "MasterPasswordUnlock", "Object");
    }


    /// <summary>
    /// A login access token has the built-in access token lifetime of the client that sent the request.
    /// </summary>
    [Theory]
    [InlineData(BitwardenClient.Web, 3600)] // 1 hour
    [InlineData(BitwardenClient.Browser, 3600)] // 1 hour
    [InlineData(BitwardenClient.Desktop, 3600)] // 1 hour
    [InlineData(BitwardenClient.Mobile, 3600)] // 1 hour
    [InlineData(BitwardenClient.Cli, 3600)] // 1 hour
    [InlineData(BitwardenClient.DirectoryConnector, 24 * 3600)]
    public async Task PasswordGrant_AccessTokenLifetime_MatchesClient(string clientId, int expectedExpiresIn)
    {
        using var factory = new IdentityApplicationFactory();
        await RegisterUserAsync(factory);

        var context = await factory.ContextFromPasswordAsync(DefaultUsername, DefaultPassword, clientId: clientId);

        using var body = await AssertDefaultTokenBodyAsync(context, expectedExpiresIn: expectedExpiresIn);
    }

    /// <summary>
    /// The access token lifetime setting applies to every interactive client. The Directory Connector keeps its own
    /// lifetime.
    /// </summary>
    [Theory]
    [InlineData(BitwardenClient.Web, 1200)] // 20 min
    [InlineData(BitwardenClient.Browser, 1200)] // 20 min
    [InlineData(BitwardenClient.Desktop, 1200)] // 20 min
    [InlineData(BitwardenClient.Mobile, 1200)] // 20 min
    [InlineData(BitwardenClient.Cli, 1200)] // 20 min
    [InlineData(BitwardenClient.DirectoryConnector, 24 * 3600)]
    public async Task PasswordGrant_AccessTokenLifetimeSetting_AppliesToInteractiveClients(
        string clientId, int expectedExpiresIn)
    {
        using var factory = new IdentityApplicationFactory();
        factory.UpdateConfiguration("globalSettings:identityServer:accessTokenLifetimeSeconds", "1200"); // 20 min
        await RegisterUserAsync(factory);

        var context = await factory.ContextFromPasswordAsync(DefaultUsername, DefaultPassword, clientId: clientId);

        using var body = await AssertDefaultTokenBodyAsync(context, expectedExpiresIn: expectedExpiresIn);
    }
}
