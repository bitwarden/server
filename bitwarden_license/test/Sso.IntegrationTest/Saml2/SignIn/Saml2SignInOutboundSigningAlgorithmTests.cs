using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models.Data;
using Bit.Core.Utilities;
using Bit.Sso.IntegrationTest.Helpers;
using Bit.Sso.Utilities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Bit.Sso.IntegrationTest.Saml2.SignIn;

/// <summary>
/// An anonymous GET to <c>/saml2/{organizationId}/SignIn</c> makes the handler build an AuthnRequest for
/// the organization's identity provider, and sign it with the configured outbound signing algorithm when
/// signing applies. An anonymous GET to <c>/saml2/{organizationId}</c> returns the service provider
/// metadata, which the handler signs with the service provider outbound signing algorithm.
/// </summary>
public class Saml2SignInOutboundSigningAlgorithmTests
{
    private const string Sha256 = "http://www.w3.org/2001/04/xmldsig-more#rsa-sha256";
    private const string Sha384 = "http://www.w3.org/2001/04/xmldsig-more#rsa-sha384";
    private const string Sha512 = "http://www.w3.org/2001/04/xmldsig-more#rsa-sha512";
    private const string Sha1 = "http://www.w3.org/2000/09/xmldsig#rsa-sha1";

    /// <summary>
    /// With the HTTP-Redirect binding, the handler signs the AuthnRequest with the stored identity provider
    /// outbound signing algorithm, so the identity provider gets the algorithm that the organization configured.
    /// </summary>
    [Theory]
    [InlineData(Sha256)]
    [InlineData(Sha384)]
    [InlineData(Sha512)]
    [InlineData("HTTP://WWW.W3.ORG/2001/04/XMLDSIG-MORE#RSA-SHA256")]
    public async Task SignIn_RedirectBinding_SignsWithTheStoredAlgorithm(string algorithm)
    {
        // Arrange
        using var arrangement = await ArrangeAsync(data => data.IdpOutboundSigningAlgorithm = algorithm);

        // Act
        using var response = await arrangement.Client.GetAsync(SignInUrl(arrangement.OrganizationId));

        // Assert
        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        var location = response.Headers.Location!.OriginalString;
        Assert.Contains("SigAlg=" + Uri.EscapeDataString(algorithm), location);
        Assert.Contains("&Signature=", location);
    }

    /// <summary>
    /// The identity provider outbound signing algorithm is optional. Without it, the handler signs with the
    /// service provider outbound signing algorithm, which applies to every identity provider of the organization.
    /// </summary>
    [Fact]
    public async Task SignIn_RedirectBindingWithoutIdpAlgorithm_SignsWithTheSpAlgorithm()
    {
        // Arrange
        using var arrangement = await ArrangeAsync(data =>
        {
            data.SpOutboundSigningAlgorithm = Sha384;
            data.IdpOutboundSigningAlgorithm = null;
        });

        // Act
        using var response = await arrangement.Client.GetAsync(SignInUrl(arrangement.OrganizationId));

        // Assert
        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.Contains("SigAlg=" + Uri.EscapeDataString(Sha384), response.Headers.Location!.OriginalString);
    }

    /// <summary>
    /// With the HTTP-POST binding, the handler returns a form that holds the AuthnRequest, signed with the stored
    /// identity provider outbound signing algorithm. A supported stored algorithm is used as stored, so existing
    /// SSO logins keep working.
    /// </summary>
    [Theory]
    [InlineData(Sha256)]
    [InlineData(Sha1)]
    public async Task SignIn_PostBinding_ReturnsFormWithRequestSignedWithTheStoredAlgorithm(string algorithm)
    {
        // Arrange
        using var arrangement = await ArrangeAsync(data =>
        {
            data.IdpBindingType = Saml2BindingType.HttpPost;
            data.IdpOutboundSigningAlgorithm = algorithm;
        });

        // Act
        using var response = await arrangement.Client.GetAsync(SignInUrl(arrangement.OrganizationId));

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var form = await response.Content.ReadAsStringAsync();
        var request = Encoding.UTF8.GetString(Convert.FromBase64String(
            Regex.Match(form, "name=\"SAMLRequest\"\\s+value=\"([^\"]*)\"").Groups[1].Value));
        Assert.Contains($"SignatureMethod Algorithm=\"{algorithm}\"", request);
    }

    /// <summary>
    /// Sign-in fails when the stored outbound signing algorithm is not a supported algorithm. The handler does
    /// not sign with another algorithm in its place, because that algorithm could be weaker than the one the
    /// organization configured.
    /// </summary>
    [Fact]
    public async Task SignIn_RedirectBindingWithUnsupportedAlgorithm_ReturnsServerError()
    {
        // Arrange
        using var arrangement = await ArrangeAsync(data => data.IdpOutboundSigningAlgorithm = "not-an-algorithm");

        // Act
        using var response = await arrangement.Client.GetAsync(SignInUrl(arrangement.OrganizationId));

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
    }

    /// <summary>
    /// The organization never signs its AuthnRequests, so the outbound signing algorithm is not used.
    /// </summary>
    [Fact]
    public async Task SignIn_NotSigningWithUnsupportedAlgorithm_RedirectsWithoutSignature()
    {
        // Arrange
        using var arrangement = await ArrangeAsync(data =>
        {
            data.SpSigningBehavior = Saml2SigningBehavior.Never;
            data.IdpOutboundSigningAlgorithm = "not-an-algorithm";
        });

        // Act
        using var response = await arrangement.Client.GetAsync(SignInUrl(arrangement.OrganizationId));

        // Assert
        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.DoesNotContain("Signature=", response.Headers.Location!.OriginalString);
    }

    /// <summary>
    /// The handler does not use an unsupported value in either outbound signing algorithm setting, with either
    /// binding. The setting holds an algorithm name, so the handler uses only the names that it recognizes.
    /// </summary>
    [Theory]
    [InlineData(Saml2BindingType.HttpRedirect, true)]
    [InlineData(Saml2BindingType.HttpRedirect, false)]
    [InlineData(Saml2BindingType.HttpPost, true)]
    [InlineData(Saml2BindingType.HttpPost, false)]
    public async Task SignIn_WithUnsupportedOutboundSigningAlgorithm_DoesNotUseIt(
        Saml2BindingType binding, bool setOnIdp)
    {
        // Arrange
        var value = typeof(UnsupportedAlgorithmMarker).AssemblyQualifiedName!;
        using var arrangement = await ArrangeAsync(data =>
        {
            data.IdpBindingType = binding;
            if (setOnIdp)
            {
                data.IdpOutboundSigningAlgorithm = value;
            }
            else
            {
                data.SpOutboundSigningAlgorithm = value;
            }
        });
        var instancesBefore = UnsupportedAlgorithmMarker.Instances;

        // Act
        using var response = await arrangement.Client.GetAsync(SignInUrl(arrangement.OrganizationId));

        // Assert
        Assert.Equal(instancesBefore, UnsupportedAlgorithmMarker.Instances);
    }

    /// <summary>
    /// The metadata page is signed with the service provider outbound signing algorithm, so the identity
    /// provider can verify the metadata that it imports.
    /// </summary>
    [Fact]
    public async Task Metadata_WithSha256_ReturnsSignedMetadata()
    {
        // Arrange
        using var arrangement = await ArrangeAsync(data =>
        {
            data.SpSigningBehavior = Saml2SigningBehavior.IfIdpWantAuthnRequestsSigned;
            data.SpOutboundSigningAlgorithm = Sha256;
        });

        // Act
        using var response = await arrangement.Client.GetAsync(MetadataUrl(arrangement.OrganizationId));

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(Sha256, await response.Content.ReadAsStringAsync());
    }

    /// <summary>
    /// The organization does not sign its AuthnRequests. The metadata is still signed, because the
    /// host has a service provider signing certificate.
    /// </summary>
    [Fact]
    public async Task Metadata_WithUnsupportedSpOutboundSigningAlgorithm_DoesNotUseIt()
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

    private static string SignInUrl(Guid organizationId) =>
        $"{SsoConfigurationData.BuildSaml2ModulePath(null, organizationId.ToString())}/SignIn?scheme={organizationId}";

    private static string MetadataUrl(Guid organizationId) =>
        SsoConfigurationData.BuildSaml2ModulePath(null, organizationId.ToString());

    /// <summary>
    /// Seeds an organization whose identity provider uses the HTTP-Redirect binding and always gets
    /// signed AuthnRequests, applies <paramref name="configure"/>, and loads the organization scheme.
    /// </summary>
    private static async Task<SignInArrangement> ArrangeAsync(Action<SsoConfigurationData> configure)
    {
        var data = new SsoConfigurationData
        {
            ConfigType = SsoType.Saml2,
            IdpEntityId = Saml2AcsPostHarness.IdpEntityId,
            IdpSingleSignOnServiceUrl = "https://idp.example.com/sso",
            IdpX509PublicCert = CoreHelpers.Base64UrlEncode(Saml2AcsPostHarness.BuildIdpCertificate().RawData),
            IdpBindingType = Saml2BindingType.HttpRedirect,
            SpSigningBehavior = Saml2SigningBehavior.Always,
        };
        configure(data);

        var testData = await new SsoTestDataBuilder()
            .WithSsoConfig(cfg => cfg!.SetData(data))
            .WithSamlSigningCertificate(Saml2AcsPostHarness.BuildIdpCertificate())
            .BuildAsync();
        var organizationId = testData.Organization!.Id;

        // The request pipeline finds the organization scheme only after the scheme provider has
        // loaded it by name.
        var scheme = await testData.Factory.Services.GetRequiredService<IAuthenticationSchemeProvider>()
            .GetSchemeAsync(organizationId.ToString());
        Assert.IsType<DynamicAuthenticationScheme>(scheme);

        var client = testData.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });
        return new SignInArrangement(testData.Factory, organizationId, client);
    }

    private sealed record SignInArrangement(
        SsoApplicationFactory Factory, Guid OrganizationId, HttpClient Client) : IDisposable
    {
        public void Dispose()
        {
            Client.Dispose();
            Factory.Dispose();
        }
    }

    /// <summary>
    /// Counts its instances. A test stores its full name as an outbound signing algorithm.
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
