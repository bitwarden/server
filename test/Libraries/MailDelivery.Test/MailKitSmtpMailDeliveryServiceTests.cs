using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Bit.Core.Models.Mail;
using Bit.Core.Platform.Mail.Delivery;
using MailKit;
using MailKit.Net.Smtp;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using NSubstitute;

namespace Bit.MailDelivery.Test;

public class MailKitSmtpMailDeliveryServiceTests
{
    private readonly MailDeliveryOptions _options;
    private readonly ILogger<MailKitSmtpMailDeliveryService> _logger;

    public MailKitSmtpMailDeliveryServiceTests()
    {
        _options = new MailDeliveryOptions();
        _logger = Substitute.For<ILogger<MailKitSmtpMailDeliveryService>>();

        _options.Smtp.Host = "unittests.example.com";
        _options.ReplyToEmail = "noreply@unittests.example.com";
    }

    private MailKitSmtpMailDeliveryService CreateSut(bool trustServer = false)
    {
        _options.Smtp.TrustServer = trustServer;
        return new MailKitSmtpMailDeliveryService(Options.Create(_options), _logger);
    }

    [Fact]
    public void ValidateServerCertificate_NoPolicyErrors_ReturnsTrue()
    {
        var sut = CreateSut();
        var result = sut.ValidateServerCertificate(null!, null, null, SslPolicyErrors.None);
        Assert.True(result);
    }

    [Fact]
    public void ValidateServerCertificate_TrustServer_AnyError_ReturnsTrue()
    {
        var sut = CreateSut(trustServer: true);
        var result = sut.ValidateServerCertificate(null!, null, null, SslPolicyErrors.RemoteCertificateNameMismatch);
        Assert.True(result);
    }

    [Fact]
    public void ValidateServerCertificate_TrustServer_ChainErrors_ReturnsTrue()
    {
        var sut = CreateSut(trustServer: true);
        var result = sut.ValidateServerCertificate(null!, null, null, SslPolicyErrors.RemoteCertificateChainErrors);
        Assert.True(result);
    }

    [Fact]
    public void ValidateServerCertificate_NameMismatch_ReturnsFalse()
    {
        var sut = CreateSut();
        var result = sut.ValidateServerCertificate(null!, null, null, SslPolicyErrors.RemoteCertificateNameMismatch);
        Assert.False(result);
    }

    [Fact]
    public void ValidateServerCertificate_ChainErrorsWithNullChain_ReturnsFalse()
    {
        var sut = CreateSut();
        var result = sut.ValidateServerCertificate(null!, null, null, SslPolicyErrors.RemoteCertificateChainErrors);
        Assert.False(result);
    }

    [Fact]
    public void ValidateServerCertificate_ChainErrors_OnlyCrlStatuses_ReturnsTrue_LogsWarning()
    {
        var sut = CreateSut();
        using var chain = new X509Chain();
        // An unbuilt chain has an empty ChainStatus; All() on empty is vacuously true,
        // exercising the CRL-only branch.

        var result = sut.ValidateServerCertificate(null!, null, chain, SslPolicyErrors.RemoteCertificateChainErrors);

        Assert.True(result);
        _logger.Received(1).Log(
            LogLevel.Warning,
            Arg.Any<EventId>(),
            Arg.Any<object>(),
            null,
            Arg.Any<Func<object, Exception, string>>());
    }

    [Fact]
    public async Task SendEmailAsync_WhenFirstAttemptThrowsAndRetrySucceeds_DoesNotThrow()
    {
        var firstClient = CreateSmtpClient(sendException: new IOException("first attempt"));
        var retryClient = CreateSmtpClient();
        var sut = CreateSutWithClients(firstClient, retryClient);

        await sut.SendEmailAsync(CreateMailMessage());

        await retryClient.Received(1).SendAsync(
            Arg.Is<MimeMessage>(m => m.Subject == "Subject"),
            Arg.Is<CancellationToken>(t => t == CancellationToken.None),
            Arg.Is<ITransferProgress>(p => p == null));
    }

    [Fact]
    public async Task SendEmailAsync_WhenBothAttemptsThrow_ThrowsMailDeliveryExceptionWrappingRetryException()
    {
        var retryException = new IOException("retry");
        var sut = CreateSutWithClients(
            CreateSmtpClient(sendException: new IOException("first attempt")),
            CreateSmtpClient(sendException: retryException));

        var exception = await Assert.ThrowsAsync<MailDeliveryException>(() => sut.SendEmailAsync(CreateMailMessage()));

        Assert.Same(retryException, exception.InnerException);
    }

    [Fact]
    public async Task SendEmailAsync_WhenDisconnectThrowsAfterSend_DoesNotThrowOrRetry()
    {
        var client = CreateSmtpClient();
        client.DisconnectAsync(true, Arg.Any<CancellationToken>()).Returns(Task.FromException(new IOException("disconnect")));
        var sut = CreateSutWithClients(client);

        await sut.SendEmailAsync(CreateMailMessage());

        await client.Received(1).SendAsync(
            Arg.Is<MimeMessage>(m => m.Subject == "Subject"),
            Arg.Is<CancellationToken>(t => t == CancellationToken.None),
            Arg.Is<ITransferProgress>(p => p == null));
    }

    [Fact]
    public async Task SendEmailAsync_WhenCancelledDuringSend_ThrowsOperationCanceledExceptionWithoutRetry()
    {
        using var cancellationTokenSource = new CancellationTokenSource();
        var client = CreateSmtpClient();
        client.SendAsync(Arg.Any<MimeMessage>(), Arg.Any<CancellationToken>(), Arg.Any<ITransferProgress>())
            .Returns(_ =>
            {
                cancellationTokenSource.Cancel();
                return Task.FromException<string>(new OperationCanceledException(cancellationTokenSource.Token));
            });
        var sut = CreateSutWithClients(client);

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => sut.SendEmailAsync(CreateMailMessage(), cancellationTokenSource.Token));
    }

    /// <remarks>
    /// The factory throws when asked for more clients than given, so a test fails if the service makes
    /// more attempts than the test expects.
    /// </remarks>
    private MailKitSmtpMailDeliveryService CreateSutWithClients(params ISmtpClient[] clients)
    {
        var remainingClients = new Queue<ISmtpClient>(clients);
        return new MailKitSmtpMailDeliveryService(Options.Create(_options), _logger, () => remainingClients.Dequeue());
    }

    private static ISmtpClient CreateSmtpClient(Exception? sendException = null)
    {
        var client = Substitute.For<ISmtpClient>();
        if (sendException != null)
        {
            client.SendAsync(Arg.Any<MimeMessage>(), Arg.Any<CancellationToken>(), Arg.Any<ITransferProgress>())
                .Returns(Task.FromException<string>(sendException));
        }

        return client;
    }

    private static MailMessage CreateMailMessage() => new()
    {
        ToEmails = new List<string> { "to@example.com" },
        Subject = "Subject",
        HtmlContent = "HtmlContent",
        TextContent = "TextContent"
    };
}
