using System.Net.Security;
using System.Security.Cryptography;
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
using Rnwood.SmtpServer;
using Rnwood.SmtpServer.Extensions.Auth;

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

    /// <remarks>
    /// The factory throws when asked for more clients than given, so a test fails if the service makes
    /// more attempts than the test expects.
    /// </remarks>
    private MailKitSmtpMailDeliveryService CreateSutWithClients(params ISmtpClient[] clients)
    {
        var remainingClients = new Queue<ISmtpClient>(clients);
        return new MailKitSmtpMailDeliveryService(
            Options.Create(_options), _logger, Substitute.For<ISmtpCredentialProvider>(), () => remainingClients.Dequeue());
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

    // SendEmailAsync creates its SmtpClient inline with no seam to substitute it, so these tests
    // authenticate against a real Rnwood.SmtpServer instance to exercise the retry-once path.

    private static int RandomPort() => Random.Shared.Next(50000, 60000);

    private static X509Certificate2 CreateSelfSignedCert(string commonName)
    {
        using var rsa = RSA.Create(2048);
        var certRequest = new CertificateRequest($"CN={commonName}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return certRequest.CreateSelfSigned(DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddYears(1));
    }

    private MailKitSmtpMailDeliveryService CreateSutForServer(
        int port, SmtpAuthType authType, ISmtpCredentialProvider credentialProvider)
    {
        _options.Smtp.Host = "localhost";
        _options.Smtp.Port = port;
        _options.Smtp.Ssl = true;
        _options.Smtp.TrustServer = true;
        _options.Smtp.AuthType = authType;
        return new MailKitSmtpMailDeliveryService(Options.Create(_options), _logger, credentialProvider);
    }

    private static Task SendTestMessageAsync(MailKitSmtpMailDeliveryService sut, CancellationToken cancellationToken)
        => sut.SendEmailAsync(new MailMessage
        {
            Subject = "Test",
            ToEmails = ["test1@example.com"],
            TextContent = "Hi",
        }, cancellationToken);

    [Fact]
    public async Task SendEmailAsync_Password_NeverCallsCredentialProvider()
    {
        var port = RandomPort();
        var behavior = new DefaultServerBehaviour(false, port, CreateSelfSignedCert("localhost"));
        behavior.AuthenticationCredentialsValidationRequiredEventHandler += (sender, args) =>
        {
            args.AuthenticationResult =
                args.Credentials is UsernameAndPasswordAuthenticationCredentials { Username: "test", Password: "password" }
                    ? AuthenticationResult.Success
                    : AuthenticationResult.Failure;
            return Task.CompletedTask;
        };
        using var smtpServer = new SmtpServer(behavior);
        smtpServer.Start();

        _options.Smtp.Username = "test";
        _options.Smtp.Password = "password";
        var credentialProvider = Substitute.For<ISmtpCredentialProvider>();
        var sut = CreateSutForServer(port, SmtpAuthType.Password, credentialProvider);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await SendTestMessageAsync(sut, cts.Token);

        await credentialProvider.DidNotReceive().GetCredentialsAsync(Arg.Any<CancellationToken>());
        await credentialProvider.DidNotReceive().InvalidateAsync(Arg.Any<SaslMechanism>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(SmtpAuthType.MicrosoftOAuth)]
    [InlineData(SmtpAuthType.CustomOAuth)]
    public async Task SendEmailAsync_OAuth_Success_CallsGetCredentialsOnceAndNeverInvalidates(SmtpAuthType authType)
    {
        var port = RandomPort();
        var behavior = new DefaultServerBehaviour(false, port, CreateSelfSignedCert("localhost"));
        behavior.AuthenticationCredentialsValidationRequiredEventHandler += (sender, args) =>
        {
            args.AuthenticationResult =
                args.Credentials is UsernameAndPasswordAuthenticationCredentials { Password: "good-token" }
                    ? AuthenticationResult.Success
                    : AuthenticationResult.Failure;
            return Task.CompletedTask;
        };
        using var smtpServer = new SmtpServer(behavior);
        smtpServer.Start();

        var credentialProvider = Substitute.For<ISmtpCredentialProvider>();
        credentialProvider.GetCredentialsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SaslMechanism>(new SaslMechanismPlain("oauth-user", "good-token")));

        var sut = CreateSutForServer(port, authType, credentialProvider);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await SendTestMessageAsync(sut, cts.Token);

        await credentialProvider.Received(1).GetCredentialsAsync(Arg.Any<CancellationToken>());
        await credentialProvider.DidNotReceive().InvalidateAsync(Arg.Any<SaslMechanism>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(SmtpAuthType.MicrosoftOAuth)]
    [InlineData(SmtpAuthType.CustomOAuth)]
    public async Task SendEmailAsync_OAuth_FirstAuthenticationRejected_InvalidatesAndRetriesOnce(SmtpAuthType authType)
    {
        var port = RandomPort();
        var behavior = new DefaultServerBehaviour(false, port, CreateSelfSignedCert("localhost"));
        behavior.AuthenticationCredentialsValidationRequiredEventHandler += (sender, args) =>
        {
            args.AuthenticationResult =
                args.Credentials is UsernameAndPasswordAuthenticationCredentials { Password: "good-token" }
                    ? AuthenticationResult.Success
                    : AuthenticationResult.Failure;
            return Task.CompletedTask;
        };
        using var smtpServer = new SmtpServer(behavior);
        smtpServer.Start();

        var rejectedCredentials = new SaslMechanismPlain("oauth-user", "bad-token");
        var acceptedCredentials = new SaslMechanismPlain("oauth-user", "good-token");
        var credentialProvider = Substitute.For<ISmtpCredentialProvider>();
        credentialProvider.GetCredentialsAsync(Arg.Any<CancellationToken>())
            .Returns(
                Task.FromResult<SaslMechanism>(rejectedCredentials),
                Task.FromResult<SaslMechanism>(acceptedCredentials));

        var sut = CreateSutForServer(port, authType, credentialProvider);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await SendTestMessageAsync(sut, cts.Token);

        await credentialProvider.Received(1).InvalidateAsync(rejectedCredentials, Arg.Any<CancellationToken>());
        await credentialProvider.Received(2).GetCredentialsAsync(Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(SmtpAuthType.MicrosoftOAuth)]
    [InlineData(SmtpAuthType.CustomOAuth)]
    public async Task SendEmailAsync_OAuth_SecondAuthenticationRejected_PropagatesAndDoesNotRetryAgain(SmtpAuthType authType)
    {
        var port = RandomPort();
        var behavior = new DefaultServerBehaviour(false, port, CreateSelfSignedCert("localhost"));
        behavior.AuthenticationCredentialsValidationRequiredEventHandler += (sender, args) =>
        {
            args.AuthenticationResult = AuthenticationResult.Failure;
            return Task.CompletedTask;
        };
        using var smtpServer = new SmtpServer(behavior);
        smtpServer.Start();

        var credentialProvider = Substitute.For<ISmtpCredentialProvider>();
        credentialProvider.GetCredentialsAsync(Arg.Any<CancellationToken>())
            .Returns(
                Task.FromResult<SaslMechanism>(new SaslMechanismPlain("oauth-user", "bad-token-1")),
                Task.FromResult<SaslMechanism>(new SaslMechanismPlain("oauth-user", "bad-token-2")));

        var sut = CreateSutForServer(port, authType, credentialProvider);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        // The outer send-retry loop (MaxSendAttempts = 2) wraps the final auth failure in
        // MailDeliveryException; persistent bad credentials are retried once per outer attempt,
        // for up to 4 total authentication attempts.
        var exception = await Assert.ThrowsAsync<MailDeliveryException>(() => SendTestMessageAsync(sut, cts.Token));
        Assert.IsType<AuthenticationException>(exception.InnerException);

        await credentialProvider.Received(4).GetCredentialsAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendEmailAsync_UnknownAuthType_ThrowsArgumentOutOfRangeException()
    {
        var port = RandomPort();
        using var smtpServer = new SmtpServer(
            new DefaultServerBehaviour(false, port, CreateSelfSignedCert("localhost")));
        smtpServer.Start();

        var sut = CreateSutForServer(port, (SmtpAuthType)999, Substitute.For<ISmtpCredentialProvider>());

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        // The outer send-retry loop wraps the final failure in MailDeliveryException.
        var exception = await Assert.ThrowsAsync<MailDeliveryException>(() => SendTestMessageAsync(sut, cts.Token));
        Assert.IsType<ArgumentOutOfRangeException>(exception.InnerException);
    }
}
