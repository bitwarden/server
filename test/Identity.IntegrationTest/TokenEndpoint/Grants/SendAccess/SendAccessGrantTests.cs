using System.Text.Json;
using Bit.Core.Auth.Identity;
using Bit.Core.Enums;
using Bit.Core.Tools.Entities;
using Bit.Core.Tools.Enums;
using Bit.Core.Tools.Models.Data;
using Bit.Core.Tools.Repositories;
using Bit.Core.Tools.SendFeatures.Queries.Interfaces;
using Bit.Identity.IdentityServer.Enums;
using Bit.Identity.IdentityServer.RequestValidators.SendAccess;
using Bit.Identity.IntegrationTest.Helpers;
using Bit.IntegrationTestCommon.Factories;
using Bit.Test.Common.Helpers;
using Duende.IdentityModel;
using Duende.IdentityServer.Validation;
using NSubstitute;
using Xunit;
using static Bit.Identity.IntegrationTest.Helpers.AccessTokenAssertions;
using static Bit.Identity.IntegrationTest.Helpers.TokenResponseAssertions;

namespace Bit.Identity.IntegrationTest.TokenEndpoint.Grants.SendAccess;

// in order to test the default case for the authentication method, we need to create a custom one so we can ensure the
// method throws as expected.
internal record AnUnknownAuthenticationMethod : SendAuthenticationMethod { }

public class SendAccessGrantTests(IdentityApplicationFactory _factory) : IClassFixture<IdentityApplicationFactory>
{
    [Fact]
    public async Task SendAccessGrant_ValidNotAuthenticatedSend_ReturnsAccessToken()
    {
        // Arrange
        var sendId = Guid.NewGuid();
        var client = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                // Mock send authentication query
                var sendAuthQuery = Substitute.For<ISendAuthenticationQuery>();
                sendAuthQuery.GetAuthenticationMethod(sendId).Returns(new NotAuthenticated());
                services.AddSingleton(sendAuthQuery);
            });
        }).CreateClient();

        var requestBody = SendAccessTestHelpers.CreateTokenRequestBody(sendId);

        // Act
        var response = await client.PostAsync("/connect/token", requestBody);

        // Assert
        await Assert.SuccessResponseAsync(response);
        var content = await response.Content.ReadAsStringAsync();
        Assert.Contains("access_token", content);
        Assert.Contains("bearer", content.ToLower());
    }

    [Fact]
    public async Task SendAccessGrant_ExistingAccessibleSend_ReturnsAccessToken()
    {
        // Arrange
        var sendId = Guid.NewGuid();
        var send = new Send
        {
            Id = sendId,
            AuthType = AuthType.None,
            Disabled = false,
            AccessCount = 0,
            MaxAccessCount = null,
            ExpirationDate = null,
            DeletionDate = DateTime.UtcNow.AddDays(1),
        };

        var client = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                // Real SendAuthenticationQuery and SendAccessGrantValidator run unmocked;
                // only the repository lookup is substituted.
                var sendRepository = Substitute.For<ISendRepository>();
                sendRepository.GetByIdAsync(sendId).Returns(send);
                services.AddSingleton(sendRepository);
            });
        }).CreateClient();

        var requestBody = SendAccessTestHelpers.CreateTokenRequestBody(sendId);

        // Act
        var response = await client.PostAsync("/connect/token", requestBody);

        // Assert
        await Assert.SuccessResponseAsync(response);
        var content = await response.Content.ReadAsStringAsync();
        Assert.Contains(OidcConstants.TokenResponse.AccessToken, content);
    }

    /// <summary>
    /// The access token for a Send keeps the claims from the Send grant validator and gets no user claims.
    /// ProfileService identifies the Send client from the IdentityServer request context, so this test runs the
    /// real token endpoint pipeline.
    /// </summary>
    [Fact]
    public async Task SendAccessGrant_ExistingAccessibleSend_AccessTokenHasSendClaimsAndNoUserClaims()
    {
        // Arrange
        var sendId = Guid.NewGuid();
        var send = new Send
        {
            Id = sendId,
            AuthType = AuthType.None,
            Disabled = false,
            AccessCount = 0,
            MaxAccessCount = null,
            ExpirationDate = null,
            DeletionDate = DateTime.UtcNow.AddDays(1),
        };

        var client = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                var sendRepository = Substitute.For<ISendRepository>();
                sendRepository.GetByIdAsync(sendId).Returns(send);
                services.AddSingleton(sendRepository);
            });
        }).CreateClient();

        var requestBody = SendAccessTestHelpers.CreateTokenRequestBody(sendId);

        // Act
        var response = await client.PostAsync("/connect/token", requestBody);

        // Assert
        await Assert.SuccessResponseAsync(response);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var payload = ReadPayload(AssertAccessTokenExists(body.RootElement));

        Assert.Equal(sendId.ToString(),
            AssertHelper.AssertJsonProperty(payload, Claims.SendAccessClaims.SendId, JsonValueKind.String).GetString());
        Assert.Equal(IdentityClientType.Send.ToString(),
            AssertHelper.AssertJsonProperty(payload, Claims.Type, JsonValueKind.String).GetString());
        Assert.Equal(sendId.ToString(),
            AssertHelper.AssertJsonProperty(payload, JwtClaimTypes.Subject, JsonValueKind.String).GetString());
        Assert.Equal(BitwardenClient.Send,
            AssertHelper.AssertJsonProperty(payload, JwtClaimTypes.ClientId, JsonValueKind.String).GetString());
        Assert.True(PayloadContainsClaimValue(payload, JwtClaimTypes.AuthenticationMethod, CustomGrantTypes.SendAccess));

        string[] userClaimTypes =
        [
            JwtClaimTypes.Email,
            JwtClaimTypes.EmailVerified,
            JwtClaimTypes.Name,
            Claims.Premium,
            Claims.SecurityStamp,
            Claims.Device,
            Claims.DeviceType,
        ];
        Assert.All(userClaimTypes, claimType => Assert.False(payload.TryGetProperty(claimType, out _), claimType));
        Assert.DoesNotContain(payload.EnumerateObject(),
            property => property.Name.StartsWith("org") || property.Name.StartsWith("provider"));
    }

    [Fact]
    public async Task SendAccessGrant_DeletedSend_ReturnsInvalidGrant()
    {
        // Arrange
        var sendId = Guid.NewGuid();

        var client = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                // A deleted (or never-existing) send: the repository returns null, so the real
                // SendAuthenticationQuery maps it to SendInaccessible and the real
                // SendAccessGrantValidator produces invalid_grant / send_id_invalid.
                var sendRepository = Substitute.For<ISendRepository>();
                sendRepository.GetByIdAsync(sendId).Returns((Send?)null);
                services.AddSingleton(sendRepository);
            });
        }).CreateClient();

        var requestBody = SendAccessTestHelpers.CreateTokenRequestBody(sendId);

        // Act
        var response = await client.PostAsync("/connect/token", requestBody);

        // Assert
        var content = await response.Content.ReadAsStringAsync();
        Assert.Contains(OidcConstants.TokenErrors.InvalidGrant, content);
        Assert.Contains(SendAccessConstants.SendIdGuidValidatorResults.InvalidSendId, content);
    }

    [Fact]
    public async Task SendAccessGrant_MissingSendId_ReturnsInvalidRequest()
    {
        // Arrange
        var client = _factory.CreateClient();

        var requestBody = new FormUrlEncodedContent([
            new KeyValuePair<string, string>(OidcConstants.TokenRequest.GrantType, CustomGrantTypes.SendAccess),
            new KeyValuePair<string, string>(OidcConstants.TokenRequest.ClientId, BitwardenClient.Send)
        ]);

        // Act
        var response = await client.PostAsync("/connect/token", requestBody);

        // Assert
        var content = await response.Content.ReadAsStringAsync();
        Assert.Contains(OidcConstants.TokenErrors.InvalidRequest, content);
        Assert.Contains($"{SendAccessConstants.TokenRequest.SendId} is required", content);
    }

    [Fact]
    public async Task SendAccessGrant_EmptySendGuid_ReturnsInvalidGrant()
    {
        // Arrange
        var sendId = Guid.Empty;
        var client = _factory.CreateClient();

        var requestBody = SendAccessTestHelpers.CreateTokenRequestBody(sendId);

        // Act
        var response = await client.PostAsync("/connect/token", requestBody);

        // Assert
        var content = await response.Content.ReadAsStringAsync();
        Assert.Contains("invalid_grant", content);
    }

    [Fact]
    public async Task SendAccessGrant_UnknownAuthenticationMethod_ThrowsInvalidOperation()
    {
        // Arrange
        var sendId = Guid.NewGuid();
        var client = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                var sendAuthQuery = Substitute.For<ISendAuthenticationQuery>();
                sendAuthQuery.GetAuthenticationMethod(sendId).Returns(new AnUnknownAuthenticationMethod());
                services.AddSingleton(sendAuthQuery);
            });
        }).CreateClient();

        var requestBody = SendAccessTestHelpers.CreateTokenRequestBody(sendId);

        // Act
        var error = await client.PostAsync("/connect/token", requestBody);

        // Assert
        // We want to parse the response and ensure we get the correct error from the server
        var content = await error.Content.ReadAsStringAsync();
        Assert.Contains("invalid_grant", content);
    }

    [Fact]
    public async Task SendAccessGrant_PasswordProtectedSend_CallsPasswordValidator()
    {
        // Arrange
        var sendId = Guid.NewGuid();
        var resourcePassword = new ResourcePassword("test-password-hash");
        var client = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                var sendAuthQuery = Substitute.For<ISendAuthenticationQuery>();
                sendAuthQuery.GetAuthenticationMethod(sendId).Returns(resourcePassword);
                services.AddSingleton(sendAuthQuery);

                // Mock password validator to return success
                var passwordValidator = Substitute.For<ISendAuthenticationMethodValidator<ResourcePassword>>();
                passwordValidator.ValidateRequestAsync(
                    Arg.Any<ExtensionGrantValidationContext>(),
                    Arg.Any<ResourcePassword>(),
                    Arg.Any<Guid>())
                    .Returns(new GrantValidationResult(
                        subject: sendId.ToString(),
                        authenticationMethod: CustomGrantTypes.SendAccess));
                services.AddSingleton(passwordValidator);
            });
        }).CreateClient();

        var requestBody = SendAccessTestHelpers.CreateTokenRequestBody(sendId, "password123");

        // Act
        var response = await client.PostAsync("/connect/token", requestBody);

        // Assert
        await Assert.SuccessResponseAsync(response);
        var content = await response.Content.ReadAsStringAsync();
        Assert.Contains("access_token", content);
        Assert.Contains("Bearer", content);
    }
}
