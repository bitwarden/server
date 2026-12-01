using System.Net;
using Bit.Core.Enums;
using Bit.Core.Tools.Enums;
using Xunit;
using static Bit.Api.IntegrationTest.Billing.ReversePremiumTrial.ReversePremiumTrialRequests;

namespace Bit.Api.IntegrationTest.Billing.ReversePremiumTrial;

/// <summary>
/// A Free user on an active reverse Premium trial can create an email-verified Send, a file Send and a cipher
/// attachment, with the Premium plan's included storage. Each case is paired with the same request from the same
/// kind of user with the flag off, and from a Free user with no trial, both of which must be refused.
/// </summary>
public class ReversePremiumTrialFileFeaturesTests : IClassFixture<ReversePremiumTrialApiApplicationFactory>
{
    private const long SmallFileBytes = 1024;

    private readonly ReversePremiumTrialApiApplicationFactory _factory;

    public ReversePremiumTrialFileFeaturesTests(ReversePremiumTrialApiApplicationFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public async Task CreateEmailVerifiedSend_IsAllowedOnlyForAnActiveTrial(
        bool flagEnabled, bool onTrial, bool expectedAllowed)
    {
        using var client = await CreateUserClientAsync(flagEnabled, onTrial);

        var response = await client.PostAsJsonAsync("/sends", EmailVerifiedSend("recipient@example.com"));

        if (expectedAllowed)
        {
            var send = await ReadOkJsonAsync(response);
            Assert.Equal((int)AuthType.Email, send.GetProperty("authType").GetInt32());
        }
        else
        {
            await AssertRefusedAsync(response, EmailVerifiedSendPremiumError);
        }
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public async Task CreateFileSend_IsAllowedOnlyForAnActiveTrial(
        bool flagEnabled, bool onTrial, bool expectedAllowed)
    {
        using var client = await CreateUserClientAsync(flagEnabled, onTrial);

        var response = await client.PostAsJsonAsync("/sends/file/v2", FileSend(SmallFileBytes));

        if (expectedAllowed)
        {
            var upload = await ReadOkJsonAsync(response);
            var send = upload.GetProperty("sendResponse");
            Assert.Equal((int)SendType.File, send.GetProperty("type").GetInt32());
            Assert.False(string.IsNullOrEmpty(send.GetProperty("file").GetProperty("id").GetString()));
        }
        else
        {
            await AssertRefusedAsync(response, FileSendPremiumError);
        }
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public async Task CreateAttachment_IsAllowedOnlyForAnActiveTrial(
        bool flagEnabled, bool onTrial, bool expectedAllowed)
    {
        using var client = await CreateUserClientAsync(flagEnabled, onTrial);
        var cipherId = await CreatePersonalCipherAsync(client);

        var response = await client.PostAsJsonAsync($"/ciphers/{cipherId}/attachment/v2", Attachment(SmallFileBytes));

        if (expectedAllowed)
        {
            var upload = await ReadOkJsonAsync(response);
            Assert.False(string.IsNullOrEmpty(upload.GetProperty("attachmentId").GetString()));
            Assert.Equal((int)FileUploadType.Direct, upload.GetProperty("fileUploadType").GetInt32());
        }
        else
        {
            await AssertRefusedAsync(response, AttachmentPremiumError);
        }
    }

    [Fact]
    public async Task CreateFileSend_ActiveTrial_StorageLimitIsThePremiumPlanStorage()
    {
        var premiumPlanStorageBytes = await _factory.GetPremiumPlanStorageBytesAsync();
        Assert.True(premiumPlanStorageBytes > 0);
        using var client = await CreateUserClientAsync(flagEnabled: true, onTrial: true,
            storageUsedBytes: premiumPlanStorageBytes - SmallFileBytes);

        var overLimit = await client.PostAsJsonAsync("/sends/file/v2", FileSend(SmallFileBytes + 1));
        var atLimit = await client.PostAsJsonAsync("/sends/file/v2", FileSend(SmallFileBytes));

        await AssertRefusedAsync(overLimit, NotEnoughStorageError);
        Assert.Equal(HttpStatusCode.OK, atLimit.StatusCode);
    }

    [Fact]
    public async Task CreateAttachment_ActiveTrial_StorageLimitIsThePremiumPlanStorage()
    {
        var premiumPlanStorageBytes = await _factory.GetPremiumPlanStorageBytesAsync();
        Assert.True(premiumPlanStorageBytes > 0);
        using var client = await CreateUserClientAsync(flagEnabled: true, onTrial: true,
            storageUsedBytes: premiumPlanStorageBytes - SmallFileBytes);
        var cipherId = await CreatePersonalCipherAsync(client);

        var overLimit = await client.PostAsJsonAsync($"/ciphers/{cipherId}/attachment/v2",
            Attachment(SmallFileBytes + 1));
        var atLimit = await client.PostAsJsonAsync($"/ciphers/{cipherId}/attachment/v2",
            Attachment(SmallFileBytes));

        await AssertRefusedAsync(overLimit, NotEnoughStorageError);
        Assert.Equal(HttpStatusCode.OK, atLimit.StatusCode);
    }

    private async Task<HttpClient> CreateUserClientAsync(bool flagEnabled, bool onTrial, long? storageUsedBytes = null)
    {
        _factory.SetReversePremiumTrialFlag(flagEnabled);
        var (user, accessToken) = await _factory.CreateFreeUserAsync();
        if (storageUsedBytes.HasValue)
        {
            await _factory.SetStorageUsedAsync(user.Id, storageUsedBytes.Value);
        }

        if (onTrial)
        {
            await _factory.StartReversePremiumTrialAsync(user.Id);
        }

        return _factory.CreateAuthedClient(accessToken);
    }
}
