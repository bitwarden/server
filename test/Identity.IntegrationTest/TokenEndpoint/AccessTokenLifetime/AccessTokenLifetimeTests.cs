using Bit.Core.Enums;
using Bit.IntegrationTestCommon.Factories;
using Xunit;
using static Bit.Identity.IntegrationTest.Helpers.PasswordGrantTestHelpers;
using static Bit.Identity.IntegrationTest.Helpers.TokenResponseAssertions;

#nullable enable

namespace Bit.Identity.IntegrationTest.TokenEndpoint.AccessTokenLifetime;

/// <summary>
/// Integration tests for the access token lifetime. The lifetime is a setting of the client, which IdentityServer
/// applies to every grant type, so these tests send <c>password</c> grant requests.
/// </summary>
public class AccessTokenLifetimeTests
{
    /// <summary>
    /// An access token has the built-in access token lifetime of the client that sent the request.
    /// </summary>
    [Theory]
    [InlineData(BitwardenClient.Web, 3600)] // 1 hour
    [InlineData(BitwardenClient.Browser, 3600)] // 1 hour
    [InlineData(BitwardenClient.Desktop, 3600)] // 1 hour
    [InlineData(BitwardenClient.Mobile, 3600)] // 1 hour
    [InlineData(BitwardenClient.Cli, 3600)] // 1 hour
    [InlineData(BitwardenClient.DirectoryConnector, 24 * 3600)]
    public async Task AccessTokenLifetime_MatchesClient(string clientId, int expectedExpiresIn)
    {
        using var factory = new IdentityApplicationFactory();
        await RegisterUserAsync(factory);

        var context = await factory.ContextFromPasswordAsync(DefaultUsername, DefaultPassword, clientId: clientId);

        using var body = await AssertDefaultTokenBodyAsync(context, expectedExpiresIn: expectedExpiresIn);
    }

    /// <summary>
    /// The access token lifetime setting lets a deployment, such as a self-hosted or FedRAMP instance, set its own
    /// access token lifetime. The setting applies to every interactive client. The Directory Connector keeps its own
    /// lifetime.
    /// </summary>
    [Theory]
    [InlineData(BitwardenClient.Web, 1200)] // 20 min
    [InlineData(BitwardenClient.Browser, 1200)] // 20 min
    [InlineData(BitwardenClient.Desktop, 1200)] // 20 min
    [InlineData(BitwardenClient.Mobile, 1200)] // 20 min
    [InlineData(BitwardenClient.Cli, 1200)] // 20 min
    [InlineData(BitwardenClient.DirectoryConnector, 24 * 3600)]
    public async Task AccessTokenLifetimeSetting_AppliesToInteractiveClients(string clientId, int expectedExpiresIn)
    {
        using var factory = new IdentityApplicationFactory();
        factory.UpdateConfiguration("globalSettings:identityServer:accessTokenLifetimeSeconds", "1200"); // 20 min
        await RegisterUserAsync(factory);

        var context = await factory.ContextFromPasswordAsync(DefaultUsername, DefaultPassword, clientId: clientId);

        using var body = await AssertDefaultTokenBodyAsync(context, expectedExpiresIn: expectedExpiresIn);
    }
}
