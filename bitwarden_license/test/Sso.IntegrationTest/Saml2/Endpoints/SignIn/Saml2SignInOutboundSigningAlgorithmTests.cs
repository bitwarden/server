using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Bit.Core.Auth.Enums;
using Bit.Core.Sso;
using Microsoft.AspNetCore.WebUtilities;
using Xunit;
using static Bit.Sso.IntegrationTest.Helpers.Saml2OutboundSigningTestHelpers;

namespace Bit.Sso.IntegrationTest.Saml2.Endpoints.SignIn;

/// <summary>
/// An anonymous GET to <c>/saml2/{organizationId}/SignIn</c> makes the handler build an AuthnRequest for
/// the organization's identity provider, and sign it with the configured outbound signing algorithm when
/// signing applies.
/// </summary>
public class Saml2SignInOutboundSigningAlgorithmTests
{
    private const string Sha256UpperCase = "HTTP://WWW.W3.ORG/2001/04/XMLDSIG-MORE#RSA-SHA256";
    private const string Sha512MixedCase = "http://www.w3.org/2001/04/xmldsig-more#RSA-SHA512";
    private const string NotAnAlgorithm = "not-an-algorithm";
    private const string LegacySha512UpperCase = "HTTP://WWW.W3.ORG/2000/09/XMLDSIG#RSA-SHA512";

    /// <summary>
    /// With the HTTP-Redirect binding, the handler signs the AuthnRequest with the stored identity provider
    /// outbound signing algorithm, so the identity provider gets the algorithm that the organization configured.
    /// </summary>
    [Theory]
    [InlineData(SamlSigningAlgorithms.Sha256)]
    [InlineData(SamlSigningAlgorithms.Sha384)]
    [InlineData(SamlSigningAlgorithms.Sha512)]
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
    /// A stored algorithm URI in another case is the same algorithm. With the HTTP-Redirect binding, the handler
    /// signs with the URI as it is defined, so the identity provider gets the standard URI.
    /// </summary>
    [Theory]
    [InlineData(Sha256UpperCase, SamlSigningAlgorithms.Sha256)]
    [InlineData(Sha512MixedCase, SamlSigningAlgorithms.Sha512)]
    public async Task SignIn_RedirectBindingWithAlgorithmInAnotherCase_SignsWithTheDefinedUri(
        string algorithm, string expected)
    {
        // Arrange
        using var arrangement = await ArrangeAsync(data => data.IdpOutboundSigningAlgorithm = algorithm);

        // Act
        using var response = await arrangement.Client.GetAsync(SignInUrl(arrangement.OrganizationId));

        // Assert
        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.Contains("SigAlg=" + Uri.EscapeDataString(expected), response.Headers.Location!.OriginalString);
    }

    /// <summary>
    /// A stored algorithm URI in another case is the same algorithm. With the HTTP-POST binding, the handler signs
    /// with the URI as it is defined, because signing with the POST binding does not accept other cases.
    /// </summary>
    [Theory]
    [InlineData(Sha256UpperCase, SamlSigningAlgorithms.Sha256)]
    [InlineData(Sha512MixedCase, SamlSigningAlgorithms.Sha512)]
    public async Task SignIn_PostBindingWithAlgorithmInAnotherCase_SignsWithTheDefinedUri(
        string algorithm, string expected)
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
        Assert.Contains($"SignatureMethod Algorithm=\"{expected}\"", await ReadPostedRequestAsync(response));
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
            data.SpOutboundSigningAlgorithm = SamlSigningAlgorithms.Sha384;
            data.IdpOutboundSigningAlgorithm = null;
        });

        // Act
        using var response = await arrangement.Client.GetAsync(SignInUrl(arrangement.OrganizationId));

        // Assert
        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.Contains("SigAlg=" + Uri.EscapeDataString(SamlSigningAlgorithms.Sha384), response.Headers.Location!.OriginalString);
    }

    /// <summary>
    /// With the HTTP-POST binding, the handler returns a form that holds the AuthnRequest, signed with the stored
    /// identity provider outbound signing algorithm. A supported stored algorithm is used as stored, so existing
    /// SSO logins keep working.
    /// </summary>
    [Theory]
    [InlineData(SamlSigningAlgorithms.Sha256)]
    [InlineData(SamlSigningAlgorithms.Sha384)]
    [InlineData(SamlSigningAlgorithms.Sha512)]
    [InlineData(SamlSigningAlgorithms.Sha1)]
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
        Assert.Contains($"SignatureMethod Algorithm=\"{algorithm}\"", await ReadPostedRequestAsync(response));
    }

    /// <summary>
    /// Older web clients saved SHA-384 and SHA-512 with a URI that .NET does not recognize. The handler signs with
    /// the algorithm that the organization chose, so sign-in works and the algorithm is not lowered.
    /// </summary>
    [Theory]
    [InlineData(Saml2BindingType.HttpRedirect, SamlSigningAlgorithms.LegacySha384, SamlSigningAlgorithms.Sha384)]
    [InlineData(Saml2BindingType.HttpRedirect, SamlSigningAlgorithms.LegacySha512, SamlSigningAlgorithms.Sha512)]
    [InlineData(Saml2BindingType.HttpPost, SamlSigningAlgorithms.LegacySha384, SamlSigningAlgorithms.Sha384)]
    [InlineData(Saml2BindingType.HttpPost, SamlSigningAlgorithms.LegacySha512, SamlSigningAlgorithms.Sha512)]
    [InlineData(Saml2BindingType.HttpRedirect, LegacySha512UpperCase, SamlSigningAlgorithms.Sha512)]
    public async Task SignIn_WithLegacyIdpAlgorithm_SignsWithTheIntendedAlgorithm(
        Saml2BindingType binding, string stored, string expected)
    {
        // Arrange
        using var arrangement = await ArrangeAsync(data =>
        {
            data.IdpBindingType = binding;
            data.IdpOutboundSigningAlgorithm = stored;
        });

        // Act
        using var response = await arrangement.Client.GetAsync(SignInUrl(arrangement.OrganizationId));

        // Assert
        Assert.Equal(expected, await ReadSignatureAlgorithmAsync(response, binding));
    }

    /// <summary>
    /// Without an identity provider outbound signing algorithm, the handler signs with the service provider
    /// outbound signing algorithm. An older SHA-384 or SHA-512 URI there also signs with the algorithm that the
    /// organization chose.
    /// </summary>
    [Theory]
    [InlineData(Saml2BindingType.HttpRedirect, SamlSigningAlgorithms.LegacySha384, SamlSigningAlgorithms.Sha384)]
    [InlineData(Saml2BindingType.HttpRedirect, SamlSigningAlgorithms.LegacySha512, SamlSigningAlgorithms.Sha512)]
    [InlineData(Saml2BindingType.HttpPost, SamlSigningAlgorithms.LegacySha384, SamlSigningAlgorithms.Sha384)]
    [InlineData(Saml2BindingType.HttpPost, SamlSigningAlgorithms.LegacySha512, SamlSigningAlgorithms.Sha512)]
    public async Task SignIn_WithLegacySpAlgorithmAndNoIdpAlgorithm_SignsWithTheIntendedAlgorithm(
        Saml2BindingType binding, string stored, string expected)
    {
        // Arrange
        using var arrangement = await ArrangeAsync(data =>
        {
            data.IdpBindingType = binding;
            data.SpOutboundSigningAlgorithm = stored;
            data.IdpOutboundSigningAlgorithm = null;
        });

        // Act
        using var response = await arrangement.Client.GetAsync(SignInUrl(arrangement.OrganizationId));

        // Assert
        Assert.Equal(expected, await ReadSignatureAlgorithmAsync(response, binding));
    }

    /// <summary>
    /// Sign-in fails when a stored outbound signing algorithm is not a supported algorithm. The handler does
    /// not sign with another algorithm in its place, because that algorithm could be weaker than the one the
    /// organization configured.
    /// </summary>
    [Theory]
    [InlineData(Saml2BindingType.HttpRedirect, true)]
    [InlineData(Saml2BindingType.HttpRedirect, false)]
    [InlineData(Saml2BindingType.HttpPost, true)]
    [InlineData(Saml2BindingType.HttpPost, false)]
    public async Task SignIn_WithUnsupportedAlgorithm_ReturnsServerError(Saml2BindingType binding, bool setOnIdp)
    {
        // Arrange
        using var arrangement = await ArrangeAsync(data =>
        {
            data.IdpBindingType = binding;
            if (setOnIdp)
            {
                data.IdpOutboundSigningAlgorithm = NotAnAlgorithm;
            }
            else
            {
                data.SpOutboundSigningAlgorithm = NotAnAlgorithm;
            }
        });

        // Act
        using var response = await arrangement.Client.GetAsync(SignInUrl(arrangement.OrganizationId));

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
    }

    /// <summary>
    /// The organization never signs its AuthnRequests, so the outbound signing algorithm is not used.
    /// </summary>
    [Fact]
    public async Task SignIn_SigningOffWithUnsupportedAlgorithm_RedirectsWithoutSignature()
    {
        // Arrange
        using var arrangement = await ArrangeAsync(data =>
        {
            data.SpSigningBehavior = Saml2SigningBehavior.Never;
            data.IdpOutboundSigningAlgorithm = NotAnAlgorithm;
        });

        // Act
        using var response = await arrangement.Client.GetAsync(SignInUrl(arrangement.OrganizationId));

        // Assert
        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.DoesNotContain("Signature=", response.Headers.Location!.OriginalString);
    }

    /// <summary>
    /// With the HTTP-Redirect binding, the handler creates the signing algorithm from its stored name. The handler
    /// passes only the names that it recognizes, so a stored type name does not create an instance of that type.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SignIn_RedirectBindingWithTypeName_DoesNotCreateTheType(bool setOnIdp)
    {
        // Arrange
        var value = typeof(UnsupportedAlgorithmMarker).AssemblyQualifiedName!;
        using var arrangement = await ArrangeAsync(data =>
        {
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
    /// Reads the AuthnRequest XML from the form that the HTTP-POST binding returns.
    /// </summary>
    private static async Task<string> ReadPostedRequestAsync(HttpResponseMessage response)
    {
        var form = await response.Content.ReadAsStringAsync();
        return Encoding.UTF8.GetString(Convert.FromBase64String(
            Regex.Match(form, "name=\"SAMLRequest\"\\s+value=\"([^\"]*)\"").Groups[1].Value));
    }

    /// <summary>
    /// Reads the signature algorithm of the AuthnRequest: the <c>SigAlg</c> query parameter of the redirect, or
    /// the <c>SignatureMethod</c> of the request in the form.
    /// </summary>
    private static async Task<string> ReadSignatureAlgorithmAsync(HttpResponseMessage response, Saml2BindingType binding)
    {
        if (binding == Saml2BindingType.HttpRedirect)
        {
            Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
            var query = QueryHelpers.ParseQuery(response.Headers.Location!.Query);
            Assert.True(query.ContainsKey("Signature"));
            return query["SigAlg"].ToString();
        }

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var request = await ReadPostedRequestAsync(response);
        return Regex.Match(request, "SignatureMethod Algorithm=\"([^\"]*)\"").Groups[1].Value;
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
