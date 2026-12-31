using System.Net;
using Bit.Icons.Services;
using Xunit;

namespace Bit.Icons.Test.Services;

public class UriServiceTests
{
    [Fact]
    public void TryGetUri_IPv6OnlyPublicHost_ReturnsValidIconUri()
    {
        var service = new UriService(_ => [IPAddress.Parse("2606:4700:4700::1111")]);

        var ok = service.TryGetUri("https://v6.example.test/favicon.ico", out var iconUri);

        Assert.True(ok);
        Assert.NotNull(iconUri);
        Assert.True(iconUri!.IsValid);
        Assert.Equal("v6.example.test", iconUri.Host);
        Assert.Equal("https://[2606:4700:4700::1111]/favicon.ico", iconUri.InnerUri.AbsoluteUri);
    }

    [Fact]
    public void TryGetUri_DualStackPublicHost_PrefersIPv4()
    {
        var service = new UriService(_ =>
        [
            IPAddress.Parse("2606:4700:4700::1111"),
            IPAddress.Parse("1.1.1.1"),
        ]);

        var ok = service.TryGetUri("https://dual.example.test/favicon.ico", out var iconUri);

        Assert.True(ok);
        Assert.NotNull(iconUri);
        Assert.True(iconUri!.IsValid);
        Assert.Equal("https://1.1.1.1/favicon.ico", iconUri.InnerUri.AbsoluteUri);
    }

    [Fact]
    public void TryGetUri_IPv4MappedIPv6PublicHost_MapsToIPv4()
    {
        var service = new UriService(_ => [IPAddress.Parse("::ffff:1.1.1.1")]);

        var ok = service.TryGetUri("https://mapped.example.test/favicon.ico", out var iconUri);

        Assert.True(ok);
        Assert.NotNull(iconUri);
        Assert.True(iconUri!.IsValid);
        Assert.Equal("https://1.1.1.1/favicon.ico", iconUri.InnerUri.AbsoluteUri);
    }

    [Theory]
    [InlineData("::1")]
    [InlineData("fe80::1")]
    [InlineData("fc00::1")]
    [InlineData("fd12:3456:789a::1")]
    [InlineData("64:ff9b::10.0.0.1")]
    public void TryGetUri_IPv6OnlyInternalHost_IsInvalid(string internalIpv6)
    {
        var service = new UriService(_ => [IPAddress.Parse(internalIpv6)]);

        var ok = service.TryGetUri("https://internal-v6.example.test/favicon.ico", out var iconUri);

        Assert.True(ok);
        Assert.NotNull(iconUri);
        Assert.False(iconUri!.IsValid);
    }

    [Fact]
    public void TryGetUri_DualStackWithInternalIPv6_FailsClosed()
    {
        var service = new UriService(_ =>
        [
            IPAddress.Parse("1.1.1.1"),
            IPAddress.Parse("fe80::1"),
        ]);

        var ok = service.TryGetUri("https://mixed.example.test/favicon.ico", out var iconUri);

        Assert.True(ok);
        Assert.NotNull(iconUri);
        Assert.False(iconUri!.IsValid);
    }

    [Fact]
    public void TryGetUri_EmptyDnsResult_ReturnsFalse()
    {
        var service = new UriService(_ => []);

        var ok = service.TryGetUri("https://empty.example.test/favicon.ico", out var iconUri);

        Assert.False(ok);
        Assert.Null(iconUri);
    }

    [Fact]
    public void TryGetUri_DirectIPv6Literal_DoesNotQueryDnsAndIsInvalid()
    {
        var dnsCalled = false;
        var service = new UriService(_ =>
        {
            dnsCalled = true;
            return [];
        });

        var ok = service.TryGetUri("https://[2606:4700:4700::1111]/favicon.ico", out var iconUri);

        Assert.False(dnsCalled);
        Assert.True(ok);
        Assert.NotNull(iconUri);
        Assert.False(iconUri!.IsValid);
    }
}
