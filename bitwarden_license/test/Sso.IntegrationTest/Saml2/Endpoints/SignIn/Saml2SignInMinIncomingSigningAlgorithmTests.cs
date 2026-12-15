using System.Net;
using Bit.Core.Sso;
using Xunit;
using static Bit.Sso.IntegrationTest.Helpers.Saml2OutboundSigningTestHelpers;

namespace Bit.Sso.IntegrationTest.Saml2.Endpoints.SignIn;

/// <summary>
/// An anonymous GET to <c>/saml2/{organizationId}/SignIn</c> sends the user to the organization's identity provider.
/// The organization sets the minimum signing algorithm that it accepts from its identity provider.
/// </summary>
public class Saml2SignInMinIncomingSigningAlgorithmTests
{
    private const string Sha256UpperCase = "HTTP://WWW.W3.ORG/2001/04/XMLDSIG-MORE#RSA-SHA256";
    private const string Sha512MixedCase = "http://www.w3.org/2001/04/xmldsig-more#RSA-SHA512";

    /// <summary>
    /// Older web clients saved SHA-384 and SHA-512 with a URI that .NET does not recognize. The handler reads that
    /// URI as the algorithm that the organization chose, so the SSO configuration loads and sign-in starts.
    /// </summary>
    [Theory]
    [InlineData(SamlSigningAlgorithms.LegacySha384)]
    [InlineData(SamlSigningAlgorithms.LegacySha512)]
    public async Task SignIn_WithLegacyMinIncomingAlgorithm_RedirectsToTheIdentityProvider(string minimum)
    {
        // Arrange
        using var arrangement = await ArrangeAsync(data => data.SpMinIncomingSigningAlgorithm = minimum);

        // Act
        using var response = await arrangement.Client.GetAsync(SignInUrl(arrangement.OrganizationId));

        // Assert
        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.StartsWith("https://idp.example.com/sso?", response.Headers.Location!.OriginalString);
    }

    /// <summary>
    /// A stored minimum incoming signing algorithm in another case is the same algorithm. The handler reads it as
    /// that algorithm, so the SSO configuration loads and sign-in starts.
    /// </summary>
    [Theory]
    [InlineData(Sha256UpperCase)]
    [InlineData(Sha512MixedCase)]
    public async Task SignIn_WithMinIncomingAlgorithmInAnotherCase_RedirectsToTheIdentityProvider(string minimum)
    {
        // Arrange
        using var arrangement = await ArrangeAsync(data => data.SpMinIncomingSigningAlgorithm = minimum);

        // Act
        using var response = await arrangement.Client.GetAsync(SignInUrl(arrangement.OrganizationId));

        // Assert
        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.StartsWith("https://idp.example.com/sso?", response.Headers.Location!.OriginalString);
    }
}
