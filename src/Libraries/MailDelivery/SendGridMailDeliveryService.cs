using System.Globalization;
using Bit.Core.Models.Mail;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SendGrid;
using SendGrid.Helpers.Mail;

namespace Bit.Core.Platform.Mail.Delivery;

internal class SendGridMailDeliveryService : IMailDeliveryService, IDisposable
{
    private const int MaxSendAttempts = 2;
    private const int RetryDelayMilliseconds = 2000;

    private readonly IHostEnvironment _hostingEnvironment;
    private readonly ILogger<SendGridMailDeliveryService> _logger;
    private readonly ISendGridClient _client;
    private readonly string? _siteName;
    private readonly string _senderTag;
    private readonly string? _replyToEmail;

    public SendGridMailDeliveryService(
        IOptions<MailDeliveryOptions> options,
        IHostEnvironment hostingEnvironment,
        ILogger<SendGridMailDeliveryService> logger)
        : this(new SendGridClient(options.Value.SendGridApiKey, options.Value.SendGridApiHost),
             options, hostingEnvironment, logger)
    {
    }

    public void Dispose()
    {
        // TODO: nothing to dispose
    }

    internal SendGridMailDeliveryService(
        ISendGridClient client,
        IOptions<MailDeliveryOptions> options,
        IHostEnvironment hostingEnvironment,
        ILogger<SendGridMailDeliveryService> logger)
    {
        var settings = options.Value;
        if (string.IsNullOrWhiteSpace(settings.SendGridApiKey))
        {
            throw new ArgumentNullException(nameof(settings.SendGridApiKey));
        }

        _hostingEnvironment = hostingEnvironment;
        _logger = logger;
        _client = client;
        _siteName = settings.SiteName;
        _senderTag = $"Server_{settings.ProjectName?.Replace(' ', '_')}";
        _replyToEmail = PunyEncoding.PunyEncode(settings.ReplyToEmail);
    }

    public async Task SendEmailAsync(MailMessage message)
    {
        var msg = new SendGridMessage();
        msg.SetFrom(new EmailAddress(_replyToEmail, _siteName));
        msg.AddTos(message.ToEmails.Select(e => new EmailAddress(PunyEncoding.PunyEncode(e))).ToList());
        if (message.BccEmails?.Any() ?? false)
        {
            msg.AddBccs(message.BccEmails.Select(e => new EmailAddress(PunyEncoding.PunyEncode(e))).ToList());
        }

        if (!string.IsNullOrWhiteSpace(message.ReplyToAddress))
        {
            msg.SetReplyTo(new EmailAddress(PunyEncoding.PunyEncode(message.ReplyToAddress)));
        }

        msg.SetSubject(message.Subject);
        msg.AddContent(MimeType.Text, message.TextContent);
        msg.AddContent(MimeType.Html, message.HtmlContent);

        msg.AddCategory($"type:{message.Category}");
        msg.AddCategory($"env:{_hostingEnvironment.EnvironmentName}");
        msg.AddCategory($"sender:{_senderTag}");

        msg.SetClickTracking(false, false);
        msg.SetOpenTracking(false);

        if (message.MetaData.TryGetValue("SendGridBypassListManagement", out var sendGridBypassListManagement) &&
            Convert.ToBoolean(sendGridBypassListManagement, CultureInfo.InvariantCulture))
        {
            msg.SetBypassListManagement(true);
        }

        for (var attempt = 1; attempt <= MaxSendAttempts; attempt++)
        {
            try
            {
                await SendAsync(msg);
                return;
            }
            catch (Exception e) when (attempt < MaxSendAttempts)
            {
                _logger.LogWarning(e, "Failed to send email. Retrying...");
            }
            catch (Exception e)
            {
                throw new MailDeliveryException(
                    $"SendGrid failed to send the email after {MaxSendAttempts} attempts.", e);
            }

            await Task.Delay(RetryDelayMilliseconds);
        }
    }

    private async Task SendAsync(SendGridMessage message)
    {
        var response = await _client.SendEmailAsync(message);
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var responseBody = await response.Body.ReadAsStringAsync();
        throw new HttpRequestException(
            $"SendGrid returned HTTP {(int)response.StatusCode}: {responseBody}", null, response.StatusCode);
    }
}
