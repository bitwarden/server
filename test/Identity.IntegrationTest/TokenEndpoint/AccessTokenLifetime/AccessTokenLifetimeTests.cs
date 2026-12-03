using Bit.Core.Enums;
using Bit.IntegrationTestCommon.Factories;
using Xunit;
using static Bit.Identity.IntegrationTest.Helpers.PasswordGrantTestHelpers;
using static Bit.Identity.IntegrationTest.Helpers.RefreshTokenGrantTestHelpers;
using static Bit.Identity.IntegrationTest.Helpers.TokenResponseAssertions;

#nullable enable

namespace Bit.Identity.IntegrationTest.TokenEndpoint.AccessTokenLifetime;

/// <summary>
/// Integration tests for the access token lifetime. The lifetime is a setting of the client. Each test runs once for
/// each grant type that issues an access token to these clients, because each grant type can stop applying the
/// lifetime of the client on its own.
/// </summary>
public class AccessTokenLifetimeTests
{
    /// <summary>
    /// An access token has the built-in access token lifetime of the client that sent the request.
    /// </summary>
    [Theory]
    [InlineData("password", BitwardenClient.Web, 3600)] // 1 hour
    [InlineData("password", BitwardenClient.Browser, 3600)] // 1 hour
    [InlineData("password", BitwardenClient.Desktop, 3600)] // 1 hour
    [InlineData("password", BitwardenClient.Mobile, 3600)] // 1 hour
    [InlineData("password", BitwardenClient.Cli, 3600)] // 1 hour
    [InlineData("password", BitwardenClient.DirectoryConnector, 24 * 3600)]
    [InlineData("refresh_token", BitwardenClient.Web, 3600)] // 1 hour
    [InlineData("refresh_token", BitwardenClient.Browser, 3600)] // 1 hour
    [InlineData("refresh_token", BitwardenClient.Desktop, 3600)] // 1 hour
    [InlineData("refresh_token", BitwardenClient.Mobile, 3600)] // 1 hour
    [InlineData("refresh_token", BitwardenClient.Cli, 3600)] // 1 hour
    [InlineData("refresh_token", BitwardenClient.DirectoryConnector, 24 * 3600)]
    public async Task AccessTokenLifetime_MatchesClient(string grantType, string clientId, int expectedExpiresIn)
    {
        using var factory = new IdentityApplicationFactory();

        var context = await RequestAccessTokenAsync(factory, grantType, clientId);

        using var body = await AssertDefaultTokenBodyAsync(context, expectedExpiresIn: expectedExpiresIn);
    }

    /// <summary>
    /// The access token lifetime setting lets a deployment, such as a self-hosted or FedRAMP instance, set its own
    /// access token lifetime. The setting applies to every interactive client. The Directory Connector keeps its own
    /// lifetime.
    /// </summary>
    [Theory]
    [InlineData("password", BitwardenClient.Web, 1200)] // 20 min
    [InlineData("password", BitwardenClient.Browser, 1200)] // 20 min
    [InlineData("password", BitwardenClient.Desktop, 1200)] // 20 min
    [InlineData("password", BitwardenClient.Mobile, 1200)] // 20 min
    [InlineData("password", BitwardenClient.Cli, 1200)] // 20 min
    [InlineData("password", BitwardenClient.DirectoryConnector, 24 * 3600)]
    [InlineData("refresh_token", BitwardenClient.Web, 1200)] // 20 min
    [InlineData("refresh_token", BitwardenClient.Browser, 1200)] // 20 min
    [InlineData("refresh_token", BitwardenClient.Desktop, 1200)] // 20 min
    [InlineData("refresh_token", BitwardenClient.Mobile, 1200)] // 20 min
    [InlineData("refresh_token", BitwardenClient.Cli, 1200)] // 20 min
    [InlineData("refresh_token", BitwardenClient.DirectoryConnector, 24 * 3600)]
    public async Task AccessTokenLifetimeSetting_AppliesToInteractiveClients(
        string grantType, string clientId, int expectedExpiresIn)
    {
        using var factory = new IdentityApplicationFactory();
        factory.UpdateConfiguration("globalSettings:identityServer:accessTokenLifetimeSeconds", "1200"); // 20 min

        var context = await RequestAccessTokenAsync(factory, grantType, clientId);

        using var body = await AssertDefaultTokenBodyAsync(context, expectedExpiresIn: expectedExpiresIn);
    }

    /// <summary>
    /// Registers the default user and sends a token request of the grant type from the client. A
    /// <c>refresh_token</c> request uses the refresh token of a password login from the same client.
    /// </summary>
    private static async Task<HttpContext> RequestAccessTokenAsync(
        IdentityApplicationFactory factory, string grantType, string clientId)
    {
        switch (grantType)
        {
            case "password":
                await RegisterUserAsync(factory);
                return await factory.ContextFromPasswordAsync(DefaultUsername, DefaultPassword, clientId: clientId);
            case "refresh_token":
                var (_, _, refreshToken) = await RegisterAndLoginWithPasswordAsync(factory, clientId);
                return await PostRefreshTokenAsync(factory, refreshToken, clientId);
            default:
                throw new ArgumentOutOfRangeException(nameof(grantType), grantType, null);
        }
    }
}
