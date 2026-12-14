using System.Net.Http.Headers;
using System.Text.Json;
using Bit.Core.Auth.IdentityServer;
using Bit.Core.Enums;
using Bit.Core.Services;
using Bit.Core.Utilities;
using Bit.Identity.IdentityServer.Enums;
using Bit.Identity.IdentityServer.RequestValidators.SendAccess;
using Duende.IdentityModel;
using NSubstitute;
using Xunit;
using static Bit.Api.IntegrationTest.Billing.ReversePremiumTrial.ReversePremiumTrialRequests;

namespace Bit.Api.IntegrationTest.Billing.ReversePremiumTrial;

/// <summary>
/// What a user created during a reverse Premium trial stays usable after the trial ends: the API still issues an
/// attachment's download URL and Sends can still be opened, while creating a new attachment or file Send is refused with the
/// existing Premium-required error. The trial is ended by moving its end date into the past with a direct
/// statement, as the end date is insert-only and cannot be changed through the repository.
/// </summary>
public class ReversePremiumTrialExpiredTests : IClassFixture<ReversePremiumTrialApiApplicationFactory>
{
    private readonly ReversePremiumTrialApiApplicationFactory _factory;

    public ReversePremiumTrialExpiredTests(ReversePremiumTrialApiApplicationFactory factory)
    {
        _factory = factory;
    }

    /// <remarks>
    /// Stops at the download URL the API issues. In a cloud host the file bytes go to and come from blob storage,
    /// not the API: the upload that follows <c>attachment/v2</c> is served only to self-hosted installations.
    /// </remarks>
    [Fact]
    public async Task ExpiredTrial_AttachmentCreatedDuringTrial_StillGetsADownloadUrlButNewAttachmentIsRefused()
    {
        _factory.SetReversePremiumTrialFlag(true);
        var (user, accessToken) = await _factory.CreateFreeUserAsync();
        await _factory.StartReversePremiumTrialAsync(user.Id);
        using var client = _factory.CreateAuthedClient(accessToken);
        var cipherId = await CreatePersonalCipherAsync(client);
        var attachmentId = (await ReadOkJsonAsync(
                await client.PostAsJsonAsync($"/ciphers/{cipherId}/attachment/v2", Attachment(1024))))
            .GetProperty("attachmentId").GetString();

        await _factory.ExpireReversePremiumTrialAsync(user.Id);

        // The trial has really ended: a new attachment is refused.
        await AssertRefusedAsync(
            await client.PostAsJsonAsync($"/ciphers/{cipherId}/attachment/v2", Attachment(1024)),
            AttachmentPremiumError);

        var attachmentData = await ReadOkJsonAsync(
            await client.GetAsync($"/ciphers/{cipherId}/attachment/{attachmentId}"));
        Assert.Equal(attachmentId, attachmentData.GetProperty("id").GetString());
        var downloadUrl = new Uri(attachmentData.GetProperty("url").GetString()!);
        Assert.Equal("/ciphers/attachment/download", downloadUrl.AbsolutePath);
    }

    [Fact]
    public async Task ExpiredTrial_SendsCreatedDuringTrial_OpenButNewFileSendIsRefused()
    {
        _factory.SetReversePremiumTrialFlag(true);
        var (user, accessToken) = await _factory.CreateFreeUserAsync();
        await _factory.StartReversePremiumTrialAsync(user.Id);
        using var client = _factory.CreateAuthedClient(accessToken);
        var recipientEmail = $"recipient-{Guid.NewGuid()}@example.com";
        var emailVerifiedSend = await ReadOkJsonAsync(
            await client.PostAsJsonAsync("/sends", EmailVerifiedSend(recipientEmail)));
        var fileSend = (await ReadOkJsonAsync(
            await client.PostAsJsonAsync("/sends/file/v2", FileSend(1024)))).GetProperty("sendResponse");

        await _factory.ExpireReversePremiumTrialAsync(user.Id);

        // The trial has really ended: a new file Send and a new email-verified Send are refused.
        await AssertRefusedAsync(await client.PostAsJsonAsync("/sends/file/v2", FileSend(1024)),
            FileSendPremiumError);
        await AssertRefusedAsync(await client.PostAsJsonAsync("/sends", EmailVerifiedSend(recipientEmail)),
            EmailVerifiedSendPremiumError);

        var emailVerifiedToken = await GetEmailVerifiedSendAccessTokenAsync(
            emailVerifiedSend.GetProperty("id").GetGuid(), recipientEmail);
        using var emailVerifiedAccess = CreateSendAccessClient(emailVerifiedToken);
        var openedEmailVerified = await ReadOkJsonAsync(await emailVerifiedAccess.PostAsync("/sends/access/", null));
        // The access response identifies the Send by its access id.
        Assert.Equal(emailVerifiedSend.GetProperty("accessId").GetString(),
            openedEmailVerified.GetProperty("id").GetString());

        var fileId = fileSend.GetProperty("file").GetProperty("id").GetString();
        var fileSendToken = await RequestSendAccessTokenAsync(
            SendAccessTokenRequest(fileSend.GetProperty("id").GetGuid()));
        Assert.NotNull(fileSendToken);
        using var fileSendAccess = CreateSendAccessClient(fileSendToken);
        var openedFileSend = await ReadOkJsonAsync(await fileSendAccess.PostAsync("/sends/access/", null));
        Assert.Equal(fileSend.GetProperty("accessId").GetString(), openedFileSend.GetProperty("id").GetString());
        var fileDownload = await ReadOkJsonAsync(await fileSendAccess.PostAsync($"/sends/access/file/{fileId}", null));
        Assert.False(string.IsNullOrEmpty(fileDownload.GetProperty("url").GetString()));
    }

    /// <summary>
    /// Runs the recipient's side of an email-verified Send: the first request makes the Identity host mail a
    /// one-time code, read here from the mail service substitute, and the second exchanges it for a token.
    /// </summary>
    private async Task<string> GetEmailVerifiedSendAccessTokenAsync(Guid sendId, string recipientEmail)
    {
        Assert.Null(await RequestSendAccessTokenAsync(SendAccessTokenRequest(sendId, recipientEmail)));

        var mailService = _factory.Identity.GetService<IMailService>();
        var oneTimeCode = mailService.ReceivedCalls()
            .Where(call => call.GetMethodInfo().Name == nameof(IMailService.SendSendEmailOtpEmailAsync)
                           && (string?)call.GetArguments()[0] == recipientEmail)
            .Select(call => (string)call.GetArguments()[1]!)
            .Last();

        var accessToken = await RequestSendAccessTokenAsync(SendAccessTokenRequest(sendId, recipientEmail, oneTimeCode));
        Assert.NotNull(accessToken);
        return accessToken;
    }

    private static FormUrlEncodedContent SendAccessTokenRequest(Guid sendId, string? email = null, string? otp = null)
    {
        var parameters = new List<KeyValuePair<string, string>>
        {
            new(OidcConstants.TokenRequest.GrantType, CustomGrantTypes.SendAccess),
            new(OidcConstants.TokenRequest.ClientId, BitwardenClient.Send),
            new(SendAccessConstants.TokenRequest.SendId, CoreHelpers.Base64UrlEncode(sendId.ToByteArray())),
            new(OidcConstants.TokenRequest.Scope, ApiScopes.ApiSendAccess),
            new("device_type", ((int)DeviceType.ChromeBrowser).ToString()),
        };
        if (email != null)
        {
            parameters.Add(new(SendAccessConstants.TokenRequest.Email, email));
        }

        if (otp != null)
        {
            parameters.Add(new(SendAccessConstants.TokenRequest.Otp, otp));
        }

        return new FormUrlEncodedContent(parameters);
    }

    /// <summary>Returns the access token, or null when the Identity host does not issue one.</summary>
    private async Task<string?> RequestSendAccessTokenAsync(FormUrlEncodedContent request)
    {
        using var identityClient = _factory.Identity.CreateClient();
        var response = await identityClient.PostAsync("/connect/token", request);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty(OidcConstants.TokenResponse.AccessToken).GetString();
    }

    private HttpClient CreateSendAccessClient(string accessToken)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }
}
