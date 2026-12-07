using System.Net;
using Bit.Icons.Models;
using Xunit;

namespace Bit.Icons.Test.Models;

public class IconUriTests
{
    [Theory]
    [InlineData("https://icon.test", "1.1.1.1", true)]
    [InlineData("https://icon.test", "2606:4700:4700::1111", true)] // Public IPv6
    [InlineData("https://icon.test:4443", "1.1.1.1", false)] // Non standard port
    [InlineData("http://test", "1.1.1.1", false)] // top level domain
    [InlineData("https://icon.test", "127.0.0.1", false)] // IP is internal
    [InlineData("https://icon.test", "::1", false)] // IPv6 loopback
    [InlineData("https://icon.test", "fe80::1", false)] // IPv6 link-local
    [InlineData("https://icon.test", "fc00::1", false)] // IPv6 unique local
    [InlineData("https://icon.test", "fd12:3456:789a::1", false)] // IPv6 unique local
    [InlineData("https://icon.test", "::", false)] // IPv6 unspecified
    [InlineData("https://icon.test", "2001:db8::1", false)] // IPv6 documentation
    [InlineData("https://icon.test", "64:ff9b::127.0.0.1", false)] // NAT64 internal IPv4
    [InlineData("https://icon.test", "::ffff:127.0.0.1", false)] // IPv4-mapped internal IPv6
    [InlineData("https://1.1.1.1", "::1", false)] // host is IP
    [InlineData("https://[2606:4700:4700::1111]", "2606:4700:4700::1111", false)] // host is IPv6 literal
    public void IsValid(string uri, string ip, bool expectedResult)
    {
        var result = new IconUri(new Uri(uri), IPAddress.Parse(ip)).IsValid;

        Assert.Equal(expectedResult, result);
    }

    [Fact]
    public void InnerUri_BracketsIPv6AddressAndPreservesHost()
    {
        var iconUri = new IconUri(new Uri("https://v6.icon.test/favicon.ico"), IPAddress.Parse("2606:4700:4700::1111"));

        Assert.True(iconUri.IsValid);
        Assert.Equal("v6.icon.test", iconUri.Host);
        Assert.Equal("https://[2606:4700:4700::1111]/favicon.ico", iconUri.InnerUri.AbsoluteUri);
    }
}
