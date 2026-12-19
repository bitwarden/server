using System.Net;
using Bit.Core.Auth.Enums;
using Bit.Core.Sso;
using Xunit;
using static Bit.Sso.IntegrationTest.Helpers.Saml2OutboundSigningTestHelpers;

namespace Bit.Sso.IntegrationTest.Saml2.Endpoints.Metadata;

/// <summary>
/// An anonymous GET to <c>/saml2/{organizationId}</c> returns the service provider metadata, which the handler
/// signs with the service provider outbound signing algorithm.
/// </summary>
public class Saml2MetadataOutboundSigningAlgorithmTests
{
    private const string Sha256UpperCase = "HTTP://WWW.W3.ORG/2001/04/XMLDSIG-MORE#RSA-SHA256";
    private const string Sha512MixedCase = "http://www.w3.org/2001/04/xmldsig-more#RSA-SHA512";
    private const string NotAnAlgorithm = "not-an-algorithm";

    /// <summary>
    /// The metadata page is signed with the service provider outbound signing algorithm, so the identity
    /// provider can verify the metadata that it imports.
    /// </summary>
    [Theory]
    [InlineData(SamlSigningAlgorithms.Sha256)]
    [InlineData(SamlSigningAlgorithms.Sha384)]
    [InlineData(SamlSigningAlgorithms.Sha512)]
    [InlineData(SamlSigningAlgorithms.Sha1)]
    public async Task Metadata_WithStoredAlgorithm_ReturnsSignedMetadata(string algorithm)
    {
        // Arrange
        using var arrangement = await ArrangeAsync(data =>
        {
            data.SpSigningBehavior = Saml2SigningBehavior.IfIdpWantAuthnRequestsSigned;
            data.SpOutboundSigningAlgorithm = algorithm;
        });

        // Act
        using var response = await arrangement.Client.GetAsync(MetadataUrl(arrangement.OrganizationId));

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(algorithm, await response.Content.ReadAsStringAsync());
    }

    /// <summary>
    /// Older web clients saved SHA-384 and SHA-512 with a URI that .NET does not recognize. The handler signs the
    /// metadata with the algorithm that the organization chose, so the metadata page loads and the algorithm is
    /// not lowered.
    /// </summary>
    [Theory]
    [InlineData(SamlSigningAlgorithms.LegacySha384, SamlSigningAlgorithms.Sha384)]
    [InlineData(SamlSigningAlgorithms.LegacySha512, SamlSigningAlgorithms.Sha512)]
    public async Task Metadata_WithLegacySpAlgorithm_SignsWithTheIntendedAlgorithm(string stored, string expected)
    {
        // Arrange
        using var arrangement = await ArrangeAsync(data =>
        {
            data.SpSigningBehavior = Saml2SigningBehavior.IfIdpWantAuthnRequestsSigned;
            data.SpOutboundSigningAlgorithm = stored;
        });

        // Act
        using var response = await arrangement.Client.GetAsync(MetadataUrl(arrangement.OrganizationId));

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var metadata = await response.Content.ReadAsStringAsync();
        Assert.Contains($"SignatureMethod Algorithm=\"{expected}\"", metadata);
        Assert.DoesNotContain(stored, metadata);
    }

    /// <summary>
    /// A stored algorithm URI in another case is the same algorithm. The metadata page is signed with the URI in
    /// the case that the XML signature standard defines.
    /// </summary>
    [Theory]
    [InlineData(Sha256UpperCase, SamlSigningAlgorithms.Sha256)]
    [InlineData(Sha512MixedCase, SamlSigningAlgorithms.Sha512)]
    public async Task Metadata_WithAlgorithmInAnotherCase_SignsWithTheDefinedUri(string algorithm, string expected)
    {
        // Arrange
        using var arrangement = await ArrangeAsync(data =>
        {
            data.SpSigningBehavior = Saml2SigningBehavior.IfIdpWantAuthnRequestsSigned;
            data.SpOutboundSigningAlgorithm = algorithm;
        });

        // Act
        using var response = await arrangement.Client.GetAsync(MetadataUrl(arrangement.OrganizationId));

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains($"SignatureMethod Algorithm=\"{expected}\"", await response.Content.ReadAsStringAsync());
    }

    /// <summary>
    /// The metadata page fails when the stored service provider outbound signing algorithm is not a supported
    /// algorithm. The handler does not sign with another algorithm in its place, because that algorithm could be
    /// weaker than the one the organization configured.
    /// </summary>
    [Fact]
    public async Task Metadata_WithUnsupportedSpAlgorithm_ReturnsServerError()
    {
        // Arrange
        using var arrangement = await ArrangeAsync(data =>
        {
            data.SpSigningBehavior = Saml2SigningBehavior.IfIdpWantAuthnRequestsSigned;
            data.SpOutboundSigningAlgorithm = NotAnAlgorithm;
        });

        // Act
        using var response = await arrangement.Client.GetAsync(MetadataUrl(arrangement.OrganizationId));

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
    }
}
