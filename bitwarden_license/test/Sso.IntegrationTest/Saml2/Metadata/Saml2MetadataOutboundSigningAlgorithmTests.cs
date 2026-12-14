using System.Net;
using Bit.Core.Auth.Enums;
using Xunit;
using static Bit.Sso.IntegrationTest.Helpers.Saml2OutboundSigningTestHelpers;

namespace Bit.Sso.IntegrationTest.Saml2.Metadata;

/// <summary>
/// An anonymous GET to <c>/saml2/{organizationId}</c> returns the service provider metadata, which the handler
/// signs with the service provider outbound signing algorithm.
/// </summary>
public class Saml2MetadataOutboundSigningAlgorithmTests
{
    private const string Sha256 = "http://www.w3.org/2001/04/xmldsig-more#rsa-sha256";
    private const string Sha384 = "http://www.w3.org/2001/04/xmldsig-more#rsa-sha384";
    private const string Sha512 = "http://www.w3.org/2001/04/xmldsig-more#rsa-sha512";

    /// <summary>
    /// The metadata page is signed with the service provider outbound signing algorithm, so the identity
    /// provider can verify the metadata that it imports.
    /// </summary>
    [Theory]
    [InlineData(Sha256)]
    [InlineData(Sha384)]
    [InlineData(Sha512)]
    public async Task Metadata_WithOfferedAlgorithm_ReturnsSignedMetadata(string algorithm)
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
    /// The metadata page does not use an unsupported service provider outbound signing algorithm. The setting
    /// holds an algorithm name, so the handler uses only the names that it recognizes.
    /// </summary>
    [Fact]
    public async Task Metadata_WithUnsupportedSpAlgorithm_DoesNotUseIt()
    {
        // Arrange
        var value = typeof(UnsupportedAlgorithmMarker).AssemblyQualifiedName!;
        using var arrangement = await ArrangeAsync(data =>
        {
            data.SpSigningBehavior = Saml2SigningBehavior.IfIdpWantAuthnRequestsSigned;
            data.SpOutboundSigningAlgorithm = value;
        });
        var instancesBefore = UnsupportedAlgorithmMarker.Instances;

        // Act
        using var response = await arrangement.Client.GetAsync(MetadataUrl(arrangement.OrganizationId));

        // Assert
        Assert.Equal(instancesBefore, UnsupportedAlgorithmMarker.Instances);
    }

    /// <summary>
    /// Counts its instances. A test stores its full name as an outbound signing algorithm. Keep this marker
    /// inside this class: xUnit runs test classes in parallel, so a marker that another class also uses would
    /// count that class's instances too.
    /// </summary>
    public sealed class UnsupportedAlgorithmMarker
    {
        private static int _instances;

        public UnsupportedAlgorithmMarker()
        {
            Interlocked.Increment(ref _instances);
        }

        public static int Instances => Volatile.Read(ref _instances);
    }
}
