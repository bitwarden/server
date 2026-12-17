using Bit.Core.Utilities;
using Bit.Identity.IdentityServer.Oidc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Bit.Identity.Test.IdentityServer.Oidc;

/// <summary>
/// The issuer metadata client built by the real registration must refuse hosts whose resolved addresses are internal.
/// </summary>
public class IssuerHttpClientSsrfTests
{
    private static HttpClient CreateClient()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOptions<Bit.Core.Settings.GlobalSettings>();
        services.AddSingleton(new Bit.Core.Settings.GlobalSettings());
        services.AddIssuerSigningKeyProvider();
        return services.BuildServiceProvider().GetRequiredService<IHttpClientFactory>()
            .CreateClient(IssuerSigningKeyProvider.HttpClientName);
    }

    [Theory]
    [InlineData("https://localhost/.well-known/openid-configuration")] // hostname resolving to 127.0.0.1 / ::1
    [InlineData("https://169.254.169.254/latest/meta-data")]
    [InlineData("https://127.0.0.1/")]
    [InlineData("https://[::1]/")]
    [InlineData("https://[64:ff9b::a9fe:a9fe]/")] // NAT64 form of 169.254.169.254
    [InlineData("https://[::a9fe:a9fe]/")] // ::/96
    [InlineData("https://[::ffff:127.0.0.1]/")] // IPv4-mapped loopback
    [InlineData("https://[::ffff:169.254.169.254]/")] // IPv4-mapped metadata address
    [InlineData("https://[::ffff:a9fe:a9fe]/")] // IPv4-mapped, hex form
    public async Task IssuerClient_RefusesInternalAddresses(string url)
    {
        using var client = CreateClient();

        await Assert.ThrowsAsync<SsrfProtectionException>(() => client.GetAsync(url));
    }

    [Fact]
    public async Task IssuerClient_LoopbackServerWithWrongNameCertificate_IsRefusedBeforeConnecting()
    {
        using var rsa = System.Security.Cryptography.RSA.Create(2048);
        var req = new System.Security.Cryptography.X509Certificates.CertificateRequest(
            "CN=wrong.example.net", rsa, System.Security.Cryptography.HashAlgorithmName.SHA256,
            System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        using var cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));

        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var accepted = 0;
        var acceptLoop = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    using var tcp = await listener.AcceptTcpClientAsync();
                    Interlocked.Increment(ref accepted);
                    await using var ssl = new System.Net.Security.SslStream(tcp.GetStream());
                    await ssl.AuthenticateAsServerAsync(cert);
                }
            }
            catch
            {
                // listener stopped or handshake rejected by the client
            }
        });

        try
        {
            var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
            using var client = CreateClient();

            await Assert.ThrowsAsync<SsrfProtectionException>(() =>
                client.GetAsync($"https://localhost:{port}/.well-known/openid-configuration"));
            await Assert.ThrowsAsync<SsrfProtectionException>(() =>
                client.GetAsync($"https://127.0.0.1:{port}/.well-known/openid-configuration"));

            Assert.Equal(0, Volatile.Read(ref accepted));
        }
        finally
        {
            listener.Stop();
            await acceptLoop;
        }
    }
}
