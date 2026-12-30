using System.Security.Claims;
using Bit.Sso.Utilities;
using Bit.Sso.Utilities.Saml2;
using Duende.IdentityModel;

namespace Bit.SSO.Test.Utilities;

public class ClaimsExtensionsTests
{
    private const string UndeclaredOid = "urn:oid:1.2.3.4.5.6.7.8.9";

    [Theory]
    [InlineData(Saml2ClaimTypes.Surname)]
    [InlineData(Saml2ClaimTypes.GivenName)]
    [InlineData(Saml2ClaimTypes.DisplayName)]
    [InlineData(Saml2ClaimTypes.CommonName)]
    [InlineData(Saml2ClaimTypes.UserId)]
    [InlineData(UndeclaredOid)]
    public void GetFirstMatch_OtherOidBeforeRequestedOid_ReturnsRequestedOidValue(string otherOid)
    {
        var claims = new[]
        {
            new Claim(otherOid, "other-value"),
            new Claim(Saml2ClaimTypes.Email, "mail@example.com"),
        };

        var value = claims.GetFirstMatch(Saml2ClaimTypes.Email);

        Assert.Equal("mail@example.com", value);
    }

    [Theory]
    [InlineData(Saml2ClaimTypes.Surname)]
    [InlineData(UndeclaredOid)]
    public void GetFirstMatch_OnlyOtherOidPresent_ReturnsNull(string otherOid)
    {
        var claims = new[] { new Claim(otherOid, "other-value") };

        var value = claims.GetFirstMatch(Saml2ClaimTypes.Email);

        Assert.Null(value);
    }

    [Theory]
    [InlineData("URN:OID:0.9.2342.19200300.100.1.3", Saml2ClaimTypes.Email)]
    [InlineData("HTTP://SCHEMAS.XMLSOAP.ORG/WS/2005/05/IDENTITY/CLAIMS/EMAILADDRESS", ClaimTypes.Email)]
    public void GetFirstMatch_UriClaimTypeWithDifferentCase_ReturnsValue(string claimType, string possibleName)
    {
        var claims = new[] { new Claim(claimType, "mail@example.com") };

        var value = claims.GetFirstMatch(possibleName);

        Assert.Equal("mail@example.com", value);
    }

    /// <summary>
    /// A URI claim type matches only the same URI. This applies to the built-in claim types and to the custom claim
    /// types that an organization administrator enters in the SSO configuration.
    /// </summary>
    [Theory]
    [InlineData("http://schemas.xmlsoap.org/ws/2005/05/identity/claims/email-address", ClaimTypes.Email)]
    [InlineData("urn:example:attribute:email", "urn:example:attribute:e-mail")]
    public void GetFirstMatch_UriClaimTypeWithDifferentPunctuation_ReturnsNull(string claimType, string possibleName)
    {
        var claims = new[] { new Claim(claimType, "mail@example.com") };

        var value = claims.GetFirstMatch(possibleName);

        Assert.Null(value);
    }

    [Fact]
    public void GetFirstMatch_ShortNameThatEqualsUriLetters_ReturnsNull()
    {
        var claims = new[] { new Claim(Saml2ClaimTypes.Email, "mail@example.com") };

        var value = claims.GetFirstMatch("urnoid");

        Assert.Null(value);
    }

    [Theory]
    [InlineData("email")]
    [InlineData("e-mail")]
    [InlineData("E_Mail")]
    [InlineData("EMAIL")]
    public void GetFirstMatch_ShortClaimTypeWithDifferentPunctuationOrCase_ReturnsValue(string claimType)
    {
        var claims = new[] { new Claim(claimType, "mail@example.com") };

        var value = claims.GetFirstMatch(JwtClaimTypes.Email);

        Assert.Equal("mail@example.com", value);
    }

    [Fact]
    public void GetFirstMatch_ManyPossibleNames_PossibleNameOrderSetsPrecedence()
    {
        var claims = new[]
        {
            new Claim("mail", "second@example.com"),
            new Claim(JwtClaimTypes.Email, "first@example.com"),
        };

        var value = claims.GetFirstMatch(JwtClaimTypes.Email, "mail");

        Assert.Equal("first@example.com", value);
    }

    [Fact]
    public void GetFirstMatch_ManyClaimsOfSameType_ReturnsFirstClaimValue()
    {
        var claims = new[]
        {
            new Claim(Saml2ClaimTypes.Email, "first@example.com"),
            new Claim(Saml2ClaimTypes.Email, "second@example.com"),
        };

        var value = claims.GetFirstMatch(Saml2ClaimTypes.Email);

        Assert.Equal("first@example.com", value);
    }

    [Fact]
    public void GetFirstMatch_NoClaims_ReturnsNull()
    {
        var value = Array.Empty<Claim>().GetFirstMatch(JwtClaimTypes.Email, Saml2ClaimTypes.Email);

        Assert.Null(value);
    }

    /// <summary>
    /// A claim type that contains no ASCII letters matches only the same claim type. It does not match a different
    /// claim type that also contains no ASCII letters.
    /// </summary>
    [Theory]
    [InlineData("имя")]
    [InlineData("名前")]
    [InlineData("12345")]
    public void GetFirstMatch_OtherClaimTypeWithoutAsciiLettersFirst_ReturnsRequestedClaimTypeValue(
        string otherClaimType)
    {
        var claims = new[]
        {
            new Claim(otherClaimType, "other@example.com"),
            new Claim("почта", "mail@example.com"),
        };

        var value = claims.GetFirstMatch("почта");

        Assert.Equal("mail@example.com", value);
    }

    [Fact]
    public void GetFirstMatch_OnlyOtherClaimTypeWithoutAsciiLetters_ReturnsNull()
    {
        var claims = new[] { new Claim("имя", "other@example.com") };

        var value = claims.GetFirstMatch("почта");

        Assert.Null(value);
    }

    /// <summary>
    /// This test covers letters-only matching while the
    /// <see cref="Core.FeatureFlagKeys.PM43656_EnableStrictClaimTypeMatching"/> feature flag is off. Remove it with
    /// the feature flag. A claim type that contains no ASCII letters matches any other claim type that contains no
    /// ASCII letters, as it did before strict matching. The first such claim wins.
    /// </summary>
    [Theory]
    [InlineData("имя")]
    [InlineData("名前")]
    [InlineData("12345")]
    public void GetFirstMatchByLettersOnly_OtherClaimTypeWithoutAsciiLettersFirst_ReturnsFirstClaimValue(
        string otherClaimType)
    {
        var claims = new[]
        {
            new Claim(otherClaimType, "other@example.com"),
            new Claim("почта", "mail@example.com"),
        };

        var value = claims.GetFirstMatchByLettersOnly("почта");

        Assert.Equal("other@example.com", value);
    }

    /// <summary>
    /// This test covers letters-only matching while the
    /// <see cref="Core.FeatureFlagKeys.PM43656_EnableStrictClaimTypeMatching"/> feature flag is off. Remove it with
    /// the feature flag. A claim type that contains no ASCII letters matches a different claim type that also
    /// contains no ASCII letters, as it did before strict matching.
    /// </summary>
    [Fact]
    public void GetFirstMatchByLettersOnly_OnlyOtherClaimTypeWithoutAsciiLetters_ReturnsValue()
    {
        var claims = new[] { new Claim("имя", "other@example.com") };

        var value = claims.GetFirstMatchByLettersOnly("почта");

        Assert.Equal("other@example.com", value);
    }

    /// <summary>
    /// This test covers letters-only matching while the
    /// <see cref="Core.FeatureFlagKeys.PM43656_EnableStrictClaimTypeMatching"/> feature flag is off. Remove it with
    /// the feature flag. A URI claim type that differs only in punctuation matches, as it did before strict matching.
    /// This applies to the built-in claim types and to the custom claim types that an organization administrator
    /// enters in the SSO configuration.
    /// </summary>
    [Theory]
    [InlineData("http://schemas.xmlsoap.org/ws/2005/05/identity/claims/email-address", ClaimTypes.Email)]
    [InlineData("urn:example:attribute:email", "urn:example:attribute:e-mail")]
    public void GetFirstMatchByLettersOnly_UriClaimTypeWithDifferentPunctuation_ReturnsValue(
        string claimType, string possibleName)
    {
        var claims = new[] { new Claim(claimType, "mail@example.com") };

        var value = claims.GetFirstMatchByLettersOnly(possibleName);

        Assert.Equal("mail@example.com", value);
    }

    /// <summary>
    /// This test covers letters-only matching while the
    /// <see cref="Core.FeatureFlagKeys.PM43656_EnableStrictClaimTypeMatching"/> feature flag is off. Remove it with
    /// the feature flag. A short claim type that differs only in punctuation or case matches, as it does with strict
    /// matching.
    /// </summary>
    [Theory]
    [InlineData("e-mail")]
    [InlineData("E_Mail")]
    public void GetFirstMatchByLettersOnly_ShortClaimTypeWithDifferentPunctuationOrCase_ReturnsValue(string claimType)
    {
        var claims = new[] { new Claim(claimType, "mail@example.com") };

        var value = claims.GetFirstMatchByLettersOnly(JwtClaimTypes.Email);

        Assert.Equal("mail@example.com", value);
    }
}
