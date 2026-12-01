using System.Net;
using System.Text.Json;
using Bit.Api.Tools.Models;
using Bit.Api.Tools.Models.Request;
using Bit.Api.Vault.Models.Request;
using Bit.Core.Tools.Enums;
using Bit.Core.Vault.Enums;
using Xunit;

namespace Bit.Api.IntegrationTest.Billing.ReversePremiumTrial;

/// <summary>
/// Request bodies for the Send and attachment endpoints. Every field the server treats as encrypted carries a
/// well-formed placeholder EncString: the server only stores Protected Data and never sees plaintext Vault Data.
/// </summary>
internal static class ReversePremiumTrialRequests
{
    public const string EncString =
        "2.AAECAwQFBgcICQoLDA0ODw==|aGVsbG8=|AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=";

    public const string EmailVerifiedSendPremiumError = "Email verified Sends require a premium membership";
    public const string FileSendPremiumError = "You must have premium status to use file Sends.";
    public const string AttachmentPremiumError = "You must have premium status to use attachments.";
    public const string NotEnoughStorageError = "Not enough storage available.";
    public const string EmergencyAccessPremiumError = "Not a premium user.";

    public static SendRequestModel EmailVerifiedSend(string recipientEmail) => new()
    {
        Type = SendType.Text,
        AuthType = AuthType.Email,
        Emails = recipientEmail,
        Key = EncString,
        Name = EncString,
        Text = new SendTextModel { Text = EncString },
        DeletionDate = DateTime.UtcNow.AddDays(7),
        Disabled = false,
    };

    public static SendRequestModel FileSend(long fileLength) => new()
    {
        Type = SendType.File,
        Key = EncString,
        Name = EncString,
        File = new SendFileModel { FileName = EncString },
        FileLength = fileLength,
        DeletionDate = DateTime.UtcNow.AddDays(7),
        Disabled = false,
    };

    public static AttachmentRequestModel Attachment(long fileSize) => new()
    {
        Key = EncString,
        FileName = EncString,
        FileSize = fileSize,
    };

    public static async Task<Guid> CreatePersonalCipherAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync("/ciphers", new CipherRequestModel
        {
            Type = CipherType.Login,
            Name = EncString,
            Data = "{}",
        });
        var cipher = await ReadOkJsonAsync(response);
        return cipher.GetProperty("id").GetGuid();
    }

    /// <summary>
    /// Asserts a 200 and returns the body. The API response models have no usable deserialization constructor,
    /// so tests read the few fields they need from the JSON.
    /// </summary>
    public static async Task<JsonElement> ReadOkJsonAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    public static async Task AssertRefusedAsync(HttpResponseMessage response, string expectedError)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(expectedError, await response.Content.ReadAsStringAsync());
    }
}
