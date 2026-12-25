using Bit.Setup;
using NSubstitute;

namespace Setup.Test;

public class NginxConfigBuilderTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory();
    private readonly Context _context;

    public NginxConfigBuilderTests()
    {
        var app = Substitute.For<Application>();
        app.RootDirectory.Returns(_dir.FullName);
        _context = new Context { App = app };
    }

    public void Dispose() => _dir.Delete(true);

    [Fact]
    public void BuildForUpdater_DefaultSslCurves_PrefersPostQuantumHybrid()
    {
        Assert.Contains("ssl_ecdh_curve X25519MLKEM768:X25519:prime256v1:secp384r1;", BuildConfig());
    }

    [Fact]
    public void BuildForUpdater_ConfiguredSslCurves_AreKept()
    {
        _context.Config.SslCurves = "X25519:prime256v1";

        Assert.Contains("ssl_ecdh_curve X25519:prime256v1;", BuildConfig());
    }

    private string BuildConfig()
    {
        new NginxConfigBuilder(_context).BuildForUpdater();
        return File.ReadAllText(Path.Combine(_dir.FullName, "nginx", "default.conf"));
    }
}
