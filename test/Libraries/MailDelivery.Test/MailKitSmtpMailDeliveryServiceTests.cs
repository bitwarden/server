using System.Net.Security;
using System.Security.Cryptography.X509Certificates;
using Bit.Core.Models.Mail;
using Bit.Core.Platform.Mail.Delivery;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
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
        return new MailKitSmtpMailDeliveryService(
            Options.Create(_options), _logger, Substitute.For<ISmtpCredentialProvider>());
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

    [Fact]
    public async Task SendEmailAsync_Password_NeverCallsCredentialProvider()
    {
        _options.Smtp.AuthType = SmtpAuthType.Password;
        _options.Smtp.Username = "test";
        _options.Smtp.Password = "password";
        var credentialProvider = Substitute.For<ISmtpCredentialProvider>();
        var client = CreateSmtpClient();
        var sut = CreateSutWithClients(credentialProvider, client);

        await sut.SendEmailAsync(CreateMailMessage());

        await client.Received(1).AuthenticateAsync("test", "password", Arg.Any<CancellationToken>());
        await client.Received(1).SendAsync(
            Arg.Any<MimeMessage>(), Arg.Any<CancellationToken>(), Arg.Any<ITransferProgress>());
        await credentialProvider.DidNotReceive().GetCredentialsAsync(Arg.Any<CancellationToken>());
        await credentialProvider.DidNotReceive().InvalidateAsync(Arg.Any<SaslMechanism>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(SmtpAuthType.MicrosoftOAuth)]
    [InlineData(SmtpAuthType.CustomOAuth)]
    public async Task SendEmailAsync_OAuth_Success_CallsGetCredentialsOnceAndNeverInvalidates(SmtpAuthType authType)
    {
        _options.Smtp.AuthType = authType;
        var mechanism = new SaslMechanismPlain("oauth-user", "good-token");
        var credentialProvider = Substitute.For<ISmtpCredentialProvider>();
        credentialProvider.GetCredentialsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SaslMechanism>(mechanism));
        var client = CreateSmtpClient();
        var sut = CreateSutWithClients(credentialProvider, client);

        await sut.SendEmailAsync(CreateMailMessage());

        await client.Received(1).AuthenticateAsync(mechanism, Arg.Any<CancellationToken>());
        await credentialProvider.Received(1).GetCredentialsAsync(Arg.Any<CancellationToken>());
        await credentialProvider.DidNotReceive().InvalidateAsync(Arg.Any<SaslMechanism>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(SmtpAuthType.MicrosoftOAuth)]
    [InlineData(SmtpAuthType.CustomOAuth)]
    public async Task SendEmailAsync_OAuth_FirstAuthenticationRejected_InvalidatesAndRetriesWithFreshCredentials(SmtpAuthType authType)
    {
        _options.Smtp.AuthType = authType;
        var rejectedCredentials = new SaslMechanismPlain("oauth-user", "bad-token");
        var acceptedCredentials = new SaslMechanismPlain("oauth-user", "good-token");
        var credentialProvider = Substitute.For<ISmtpCredentialProvider>();
        credentialProvider.GetCredentialsAsync(Arg.Any<CancellationToken>())
            .Returns(
                Task.FromResult<SaslMechanism>(rejectedCredentials),
                Task.FromResult<SaslMechanism>(acceptedCredentials));

        var firstClient = CreateSmtpClient(authException: new AuthenticationException("rejected"));
        var secondClient = CreateSmtpClient();
        var sut = CreateSutWithClients(credentialProvider, firstClient, secondClient);

        await sut.SendEmailAsync(CreateMailMessage());

        await credentialProvider.Received(1).InvalidateAsync(rejectedCredentials, Arg.Any<CancellationToken>());
        await credentialProvider.Received(2).GetCredentialsAsync(Arg.Any<CancellationToken>());
        await secondClient.Received(1).AuthenticateAsync(acceptedCredentials, Arg.Any<CancellationToken>());
        await secondClient.Received(1).SendAsync(
            Arg.Any<MimeMessage>(), Arg.Any<CancellationToken>(), Arg.Any<ITransferProgress>());
        await firstClient.DidNotReceive().SendAsync(
            Arg.Any<MimeMessage>(), Arg.Any<CancellationToken>(), Arg.Any<ITransferProgress>());
    }

    [Theory]
    [InlineData(SmtpAuthType.MicrosoftOAuth)]
    [InlineData(SmtpAuthType.CustomOAuth)]
    public async Task SendEmailAsync_OAuth_AuthenticationRejectedTwice_ThrowsMailDeliveryExceptionWrappingAuthenticationException(SmtpAuthType authType)
    {
        _options.Smtp.AuthType = authType;
        var credentialProvider = Substitute.For<ISmtpCredentialProvider>();
        credentialProvider.GetCredentialsAsync(Arg.Any<CancellationToken>())
            .Returns(
                Task.FromResult<SaslMechanism>(new SaslMechanismPlain("oauth-user", "bad-token-1")),
                Task.FromResult<SaslMechanism>(new SaslMechanismPlain("oauth-user", "bad-token-2")));

        var firstClient = CreateSmtpClient(authException: new AuthenticationException("rejected"));
        var secondClient = CreateSmtpClient(authException: new AuthenticationException("rejected"));
        var sut = CreateSutWithClients(credentialProvider, firstClient, secondClient);

        var exception = await Assert.ThrowsAsync<MailDeliveryException>(() => sut.SendEmailAsync(CreateMailMessage()));

        Assert.IsType<AuthenticationException>(exception.InnerException);
        await credentialProvider.Received(2).GetCredentialsAsync(Arg.Any<CancellationToken>());
        await credentialProvider.Received(2).InvalidateAsync(Arg.Any<SaslMechanism>(), Arg.Any<CancellationToken>());
        await firstClient.DidNotReceive().SendAsync(
            Arg.Any<MimeMessage>(), Arg.Any<CancellationToken>(), Arg.Any<ITransferProgress>());
        await secondClient.DidNotReceive().SendAsync(
            Arg.Any<MimeMessage>(), Arg.Any<CancellationToken>(), Arg.Any<ITransferProgress>());
    }

    [Fact]
    public async Task SendEmailAsync_UnknownAuthType_ThrowsMailDeliveryExceptionWrappingArgumentOutOfRangeException()
    {
        _options.Smtp.AuthType = (SmtpAuthType)999;
        var sut = CreateSutWithClients(CreateSmtpClient(), CreateSmtpClient());

        var exception = await Assert.ThrowsAsync<MailDeliveryException>(() => sut.SendEmailAsync(CreateMailMessage()));

        Assert.IsType<ArgumentOutOfRangeException>(exception.InnerException);
    }

    /// <remarks>
    /// The factory throws when asked for more clients than given, so a test fails if the service makes
    /// more attempts than the test expects.
    /// </remarks>
    private MailKitSmtpMailDeliveryService CreateSutWithClients(params ISmtpClient[] clients)
        => CreateSutWithClients(Substitute.For<ISmtpCredentialProvider>(), clients);

    private MailKitSmtpMailDeliveryService CreateSutWithClients(
        ISmtpCredentialProvider credentialProvider, params ISmtpClient[] clients)
    {
        var remainingClients = new Queue<ISmtpClient>(clients);
        return new MailKitSmtpMailDeliveryService(
            Options.Create(_options), _logger, credentialProvider, () => remainingClients.Dequeue());
    }

    private static ISmtpClient CreateSmtpClient(Exception? sendException = null, Exception? authException = null)
    {
        var client = Substitute.For<ISmtpClient>();
        if (authException != null)
        {
            client.AuthenticateAsync(Arg.Any<SaslMechanism>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromException(authException));
        }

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
