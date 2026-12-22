using System.Net;
using Bit.Core.Models.Mail;
using Bit.Core.Platform.Mail.Delivery;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using SendGrid;
using SendGrid.Helpers.Mail;

namespace Bit.MailDelivery.Test;

public class SendGridMailDeliveryServiceTests : IDisposable
{
    private readonly SendGridMailDeliveryService _sut;

    private readonly MailDeliveryOptions _options;
    private readonly IHostEnvironment _hostingEnvironment;
    private readonly ILogger<SendGridMailDeliveryService> _logger;
    private readonly ISendGridClient _sendGridClient;

    public SendGridMailDeliveryServiceTests()
    {
        _options = new MailDeliveryOptions
        {
            SendGridApiKey = "SendGridApiKey",
            SendGridApiHost = "https://api.sendgrid.com",
            ReplyToEmail = "no-reply@bitwarden.com"
        };

        _hostingEnvironment = Substitute.For<IHostEnvironment>();
        _logger = Substitute.For<ILogger<SendGridMailDeliveryService>>();
        _sendGridClient = Substitute.For<ISendGridClient>();

        _sut = new SendGridMailDeliveryService(
            _sendGridClient,
            Options.Create(_options),
            _hostingEnvironment,
            _logger
        );
    }

    public void Dispose()
    {
        _sut?.Dispose();
    }

    [Fact]
    public async Task SendEmailAsync_CallsSendEmailAsync_WhenMessageIsValid()
    {
        var mailMessage = new MailMessage
        {
            ToEmails = new List<string> { "ToEmails" },
            BccEmails = new List<string> { "BccEmails" },
            Subject = "Subject",
            HtmlContent = "HtmlContent",
            TextContent = "TextContent",
            Category = "Category"
        };

        _sendGridClient.SendEmailAsync(Arg.Any<SendGridMessage>()).Returns(
            new Response(System.Net.HttpStatusCode.OK, null, null));
        await _sut.SendEmailAsync(mailMessage);

        await _sendGridClient.Received(1).SendEmailAsync(
            Arg.Do<SendGridMessage>(msg =>
            {
                msg.Received(1).AddTos(new List<EmailAddress> { new EmailAddress(mailMessage.ToEmails.First()) });
                msg.Received(1).AddBccs(new List<EmailAddress> { new EmailAddress(mailMessage.ToEmails.First()) });

                Assert.Equal(mailMessage.Subject, msg.Subject);
                Assert.Equal(mailMessage.HtmlContent, msg.HtmlContent);
                Assert.Equal(mailMessage.TextContent, msg.PlainTextContent);

                Assert.Contains("type:Category", msg.Categories);
                Assert.Contains(msg.Categories, x => x.StartsWith("env:"));
                Assert.Contains(msg.Categories, x => x.StartsWith("sender:"));

                msg.Received(1).SetClickTracking(false, false);
                msg.Received(1).SetOpenTracking(false);
            }));
    }

    [Fact]
    public async Task SendEmailAsync_WithReplyToAddress_SetsReplyTo()
    {
        var captured = await CaptureMessageAsync("support@bitwarden.com");

        Assert.Equal("support@bitwarden.com", captured.ReplyTo.Email);
        Assert.Equal("no-reply@bitwarden.com", captured.From.Email);
    }

    [Fact]
    public async Task SendEmailAsync_WithoutReplyToAddress_LeavesReplyToUnset()
    {
        var captured = await CaptureMessageAsync(replyToAddress: null);

        Assert.Null(captured.ReplyTo);
    }

    [Fact]
    public async Task SendEmailAsync_WhenFirstAttemptThrowsAndRetrySucceeds_DoesNotThrow()
    {
        _sendGridClient.SendEmailAsync(Arg.Any<SendGridMessage>()).Returns(
            _ => Task.FromException<Response>(new HttpRequestException("first attempt")),
            _ => Task.FromResult(new Response(HttpStatusCode.OK, null, null)));

        await _sut.SendEmailAsync(CreateMailMessage());

        await _sendGridClient.Received(2).SendEmailAsync(Arg.Is<SendGridMessage>(m => m.Personalizations[0].Subject == "Subject"));
    }

    [Fact]
    public async Task SendEmailAsync_WhenFirstAttemptThrowsAndRetryReturnsNonSuccess_ThrowsMailDeliveryExceptionWithRetryStatus()
    {
        _sendGridClient.SendEmailAsync(Arg.Any<SendGridMessage>()).Returns(
            _ => Task.FromException<Response>(new HttpRequestException("first attempt")),
            _ => Task.FromResult(new Response(HttpStatusCode.InternalServerError, new StringContent("error"), null)));

        var exception = await Assert.ThrowsAsync<MailDeliveryException>(() => _sut.SendEmailAsync(CreateMailMessage()));

        var innerException = Assert.IsType<HttpRequestException>(exception.InnerException);
        Assert.Equal(HttpStatusCode.InternalServerError, innerException.StatusCode);
        await _sendGridClient.Received(2).SendEmailAsync(Arg.Is<SendGridMessage>(m => m.Personalizations[0].Subject == "Subject"));
    }

    [Fact]
    public async Task SendEmailAsync_WhenFirstAttemptReturnsNonSuccessAndRetrySucceeds_DoesNotThrow()
    {
        _sendGridClient.SendEmailAsync(Arg.Any<SendGridMessage>()).Returns(
            new Response(HttpStatusCode.InternalServerError, new StringContent("error"), null),
            new Response(HttpStatusCode.OK, null, null));

        await _sut.SendEmailAsync(CreateMailMessage());

        await _sendGridClient.Received(2).SendEmailAsync(Arg.Is<SendGridMessage>(m => m.Personalizations[0].Subject == "Subject"));
    }

    [Fact]
    public async Task SendEmailAsync_WhenBothAttemptsReturnNonSuccess_ThrowsMailDeliveryExceptionWithRetryStatusAndBody()
    {
        _sendGridClient.SendEmailAsync(Arg.Any<SendGridMessage>()).Returns(
            new Response(HttpStatusCode.ServiceUnavailable, new StringContent("first attempt body"), null),
            new Response(HttpStatusCode.InternalServerError, new StringContent("retry body"), null));

        var exception = await Assert.ThrowsAsync<MailDeliveryException>(() => _sut.SendEmailAsync(CreateMailMessage()));

        var innerException = Assert.IsType<HttpRequestException>(exception.InnerException);
        Assert.Equal(HttpStatusCode.InternalServerError, innerException.StatusCode);
        Assert.Equal("SendGrid returned HTTP 500: retry body", innerException.Message);
        await _sendGridClient.Received(2).SendEmailAsync(Arg.Is<SendGridMessage>(m => m.Personalizations[0].Subject == "Subject"));
    }

    [Fact]
    public async Task SendEmailAsync_WhenFirstAttemptReturnsNonSuccessAndRetryThrows_ThrowsMailDeliveryExceptionWithoutThirdAttempt()
    {
        var retryException = new HttpRequestException("retry");
        _sendGridClient.SendEmailAsync(Arg.Any<SendGridMessage>()).Returns(
            _ => Task.FromResult(new Response(HttpStatusCode.InternalServerError, new StringContent("error"), null)),
            _ => Task.FromException<Response>(retryException),
            _ => Task.FromResult(new Response(HttpStatusCode.OK, null, null)));

        var exception = await Assert.ThrowsAsync<MailDeliveryException>(() => _sut.SendEmailAsync(CreateMailMessage()));

        Assert.Same(retryException, exception.InnerException);
        await _sendGridClient.Received(2).SendEmailAsync(Arg.Is<SendGridMessage>(m => m.Personalizations[0].Subject == "Subject"));
    }

    [Fact]
    public async Task SendEmailAsync_WhenBothAttemptsThrow_ThrowsMailDeliveryExceptionWrappingRetryException()
    {
        var retryException = new HttpRequestException("retry");
        _sendGridClient.SendEmailAsync(Arg.Any<SendGridMessage>()).Returns(
            _ => Task.FromException<Response>(new HttpRequestException("first attempt")),
            _ => Task.FromException<Response>(retryException));

        var exception = await Assert.ThrowsAsync<MailDeliveryException>(() => _sut.SendEmailAsync(CreateMailMessage()));

        Assert.Same(retryException, exception.InnerException);
        await _sendGridClient.Received(2).SendEmailAsync(Arg.Is<SendGridMessage>(m => m.Personalizations[0].Subject == "Subject"));
    }

    private static MailMessage CreateMailMessage() => new()
    {
        ToEmails = new List<string> { "to@example.com" },
        Subject = "Subject",
        HtmlContent = "HtmlContent",
        TextContent = "TextContent"
    };

    /// <remarks>
    /// Captures at call time and asserts outside the callback: an <c>Arg.Do</c> passed to
    /// <c>Received()</c> never runs, so assertions placed inside one do not execute.
    /// </remarks>
    private async Task<SendGridMessage> CaptureMessageAsync(string? replyToAddress)
    {
        SendGridMessage? captured = null;
        _sendGridClient.SendEmailAsync(Arg.Do<SendGridMessage>(m => captured = m))
            .Returns(new Response(System.Net.HttpStatusCode.OK, null, null));

        await _sut.SendEmailAsync(new MailMessage
        {
            ToEmails = new List<string> { "to@example.com" },
            Subject = "Subject",
            HtmlContent = "HtmlContent",
            TextContent = "TextContent",
            ReplyToAddress = replyToAddress
        });

        Assert.NotNull(captured);
        return captured;
    }
}
