using Bit.Core.Sso;
using Xunit;

namespace Bit.Core.Test.Auth.Sso;

public class SamlSigningAlgorithmsTests
{
    [Fact]
    public void Constants_MatchTheXmlSignatureAlgorithmUris()
    {
        Assert.Equal("http://www.w3.org/2001/04/xmldsig-more#rsa-sha256", SamlSigningAlgorithms.Sha256);
        Assert.Equal("http://www.w3.org/2001/04/xmldsig-more#rsa-sha384", SamlSigningAlgorithms.Sha384);
        Assert.Equal("http://www.w3.org/2001/04/xmldsig-more#rsa-sha512", SamlSigningAlgorithms.Sha512);
        Assert.Equal("http://www.w3.org/2000/09/xmldsig#rsa-sha1", SamlSigningAlgorithms.Sha1);
        Assert.Equal("http://www.w3.org/2000/09/xmldsig#rsa-sha384", SamlSigningAlgorithms.LegacySha384);
        Assert.Equal("http://www.w3.org/2000/09/xmldsig#rsa-sha512", SamlSigningAlgorithms.LegacySha512);
    }

    [Fact]
    public void Default_IsSha256()
    {
        Assert.Equal(SamlSigningAlgorithms.Sha256, SamlSigningAlgorithms.Default);
    }

    [Fact]
    public void GetEnumerable_ReturnsTheAlgorithmsOfferedForNewConfigurations()
    {
        Assert.Equal(
            [SamlSigningAlgorithms.Sha256, SamlSigningAlgorithms.Sha384, SamlSigningAlgorithms.Sha512],
            SamlSigningAlgorithms.GetEnumerable());
    }

    [Theory]
    [InlineData("http://www.w3.org/2001/04/xmldsig-more#rsa-sha256")]
    [InlineData("http://www.w3.org/2001/04/xmldsig-more#rsa-sha384")]
    [InlineData("http://www.w3.org/2001/04/xmldsig-more#rsa-sha512")]
    [InlineData("http://www.w3.org/2000/09/xmldsig#rsa-sha1")]
    [InlineData("http://www.w3.org/2000/09/xmldsig#rsa-sha384")]
    [InlineData("http://www.w3.org/2000/09/xmldsig#rsa-sha512")]
    [InlineData("HTTP://WWW.W3.ORG/2001/04/XMLDSIG-MORE#RSA-SHA256")]
    public void IsKnown_StoredAlgorithmUri_ReturnsTrue(string value)
    {
        Assert.True(SamlSigningAlgorithms.IsKnown(value));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("not-an-algorithm")]
    [InlineData("Example.Payload.Marker, Example.Payload")]
    [InlineData(" http://www.w3.org/2001/04/xmldsig-more#rsa-sha256")]
    [InlineData("http://www.w3.org/2001/04/xmldsig-more#rsa-sha256 ")]
    [InlineData("http://example.com/2001/04/xmldsig-more#rsa-sha256")]
    [InlineData("http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha256")]
    [InlineData("http://www.w3.org/2000/09/xmldsig#rsa-sha256")]
    public void IsKnown_OtherValue_ReturnsFalse(string? value)
    {
        Assert.False(SamlSigningAlgorithms.IsKnown(value));
    }
}
