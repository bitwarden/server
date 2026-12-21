using Bit.Core.Sso;
using Xunit;

namespace Bit.Core.Test.Auth.Sso;

public class SamlSigningAlgorithmsTests
{
    private const string Sha256UpperCase = "HTTP://WWW.W3.ORG/2001/04/XMLDSIG-MORE#RSA-SHA256";
    private const string Sha384UpperCase = "HTTP://WWW.W3.ORG/2001/04/XMLDSIG-MORE#RSA-SHA384";
    private const string Sha512UpperCase = "HTTP://WWW.W3.ORG/2001/04/XMLDSIG-MORE#RSA-SHA512";
    private const string Sha512MixedCase = "http://www.w3.org/2001/04/xmldsig-more#RSA-SHA512";
    private const string Sha1UpperCase = "HTTP://WWW.W3.ORG/2000/09/XMLDSIG#RSA-SHA1";
    private const string Sha256MixedCase = "http://www.W3.org/2001/04/xmldsig-more#RSA-sha256";
    private const string LegacySha384UpperCase = "HTTP://WWW.W3.ORG/2000/09/XMLDSIG#RSA-SHA384";
    private const string LegacySha512UpperCase = "HTTP://WWW.W3.ORG/2000/09/XMLDSIG#RSA-SHA512";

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
    [InlineData(SamlSigningAlgorithms.Sha256)]
    [InlineData(SamlSigningAlgorithms.Sha384)]
    [InlineData(SamlSigningAlgorithms.Sha512)]
    [InlineData(SamlSigningAlgorithms.Sha1)]
    [InlineData(SamlSigningAlgorithms.LegacySha384)]
    [InlineData(SamlSigningAlgorithms.LegacySha512)]
    [InlineData(Sha256UpperCase)]
    [InlineData(Sha1UpperCase)]
    [InlineData(Sha256MixedCase)]
    [InlineData(LegacySha384UpperCase)]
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
    [InlineData(" " + SamlSigningAlgorithms.Sha256)]
    [InlineData(SamlSigningAlgorithms.Sha256 + " ")]
    [InlineData("http://example.com/2001/04/xmldsig-more#rsa-sha256")]
    [InlineData("http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha256")]
    [InlineData("http://www.w3.org/2000/09/xmldsig#rsa-sha256")]
    public void IsKnown_OtherValue_ReturnsFalse(string? value)
    {
        Assert.False(SamlSigningAlgorithms.IsKnown(value));
    }

    [Theory]
    [InlineData(SamlSigningAlgorithms.Sha256, SamlSigningAlgorithms.Sha256)]
    [InlineData(SamlSigningAlgorithms.Sha384, SamlSigningAlgorithms.Sha384)]
    [InlineData(SamlSigningAlgorithms.Sha512, SamlSigningAlgorithms.Sha512)]
    [InlineData(SamlSigningAlgorithms.Sha1, SamlSigningAlgorithms.Sha1)]
    [InlineData(SamlSigningAlgorithms.LegacySha384, SamlSigningAlgorithms.Sha384)]
    [InlineData(SamlSigningAlgorithms.LegacySha512, SamlSigningAlgorithms.Sha512)]
    [InlineData(Sha256UpperCase, SamlSigningAlgorithms.Sha256)]
    [InlineData(Sha384UpperCase, SamlSigningAlgorithms.Sha384)]
    [InlineData(Sha512UpperCase, SamlSigningAlgorithms.Sha512)]
    [InlineData(Sha1UpperCase, SamlSigningAlgorithms.Sha1)]
    [InlineData(Sha256MixedCase, SamlSigningAlgorithms.Sha256)]
    [InlineData(Sha512MixedCase, SamlSigningAlgorithms.Sha512)]
    [InlineData(LegacySha384UpperCase, SamlSigningAlgorithms.Sha384)]
    [InlineData(LegacySha512UpperCase, SamlSigningAlgorithms.Sha512)]
    public void GetCanonicalUri_KnownUri_ReturnsTheUriAsDefined(string value, string expected)
    {
        Assert.Equal(expected, SamlSigningAlgorithms.GetCanonicalUri(value));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("not-an-algorithm")]
    [InlineData(" " + SamlSigningAlgorithms.Sha256)]
    [InlineData(" " + SamlSigningAlgorithms.LegacySha384)]
    [InlineData(SamlSigningAlgorithms.LegacySha512 + " ")]
    [InlineData("http://www.w3.org/2000/09/xmldsig#rsa-sha256")]
    [InlineData("http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha256")]
    public void GetCanonicalUri_OtherValue_ReturnsItUnchanged(string value)
    {
        Assert.Equal(value, SamlSigningAlgorithms.GetCanonicalUri(value));
    }
}
