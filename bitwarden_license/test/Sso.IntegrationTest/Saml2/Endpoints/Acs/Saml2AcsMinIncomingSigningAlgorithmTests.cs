using System.Net;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Bit.Core.Sso;
using Bit.Sso.IntegrationTest.Helpers;
using Sustainsys.Saml2;
using Xunit;

namespace Bit.Sso.IntegrationTest.Saml2.Endpoints.Acs;

/// <summary>
/// Posts a signed SAML response to the assertion consumer service (ACS) URL through the whole request pipeline.
/// The organization sets the minimum signing algorithm that it accepts from its identity provider. The identity
/// provider allows unsolicited responses, so the handler reaches the signature validation. The test host returns
/// an unhandled exception as a problem details body, and the tests read the exception from that body.
/// </summary>
public class Saml2AcsMinIncomingSigningAlgorithmTests
{
    private const string WeakerThanMinimumMessage = "is weaker than the minimum accepted";
    private const string Sha384UpperCase = "HTTP://WWW.W3.ORG/2001/04/XMLDSIG-MORE#RSA-SHA384";
    private const string Sha512MixedCase = "http://www.w3.org/2001/04/xmldsig-more#RSA-SHA512";

    /// <summary>
    /// Older web clients saved SHA-384 and SHA-512 with a URI that .NET does not recognize, and a stored URI can be in
    /// another case. The handler reads the stored minimum as the algorithm that the organization chose, so a response
    /// signed with that algorithm or a stronger one passes the signature validation.
    /// </summary>
    [Theory]
    [InlineData(SamlSigningAlgorithms.LegacySha384, SamlSigningAlgorithms.Sha384)]
    [InlineData(SamlSigningAlgorithms.LegacySha384, SamlSigningAlgorithms.Sha512)]
    [InlineData(SamlSigningAlgorithms.LegacySha512, SamlSigningAlgorithms.Sha512)]
    [InlineData(Sha384UpperCase, SamlSigningAlgorithms.Sha384)]
    [InlineData(Sha512MixedCase, SamlSigningAlgorithms.Sha512)]
    public async Task AcsPost_MinimumInAnotherFormAndAssertionSignedAtOrAboveIt_PassesSignatureValidation(
        string minimum, string signingAlgorithm)
    {
        // Arrange
        var idpCertificate = Saml2AcsPostHarness.BuildIdpCertificate();
        using var arrangement = await Saml2AcsPostHarness.ArrangeAsync(
            BuildAssertion(), idpCertificate: idpCertificate, allowUnsolicitedResponse: true,
            minIncomingSigningAlgorithm: minimum);
        var responseXml = Saml2AcsPostHarness.BuildResponseXml(
            SignAssertion(idpCertificate, signingAlgorithm), includeSuccessStatus: true);

        // Act
        using var response = await Saml2AcsPostHarness.PostAcsAsync(
            arrangement.Client, arrangement.OrganizationId, responseXml, includeSchemeQuery: true);

        // Assert
        var (_, details) = await ReadExceptionAsync(response);
        Assert.DoesNotContain("ValidateSignature", details);
        Assert.Contains("Saml2Response.CreateClaims", details);
    }

    /// <summary>
    /// The handler reads an older SHA-384 or SHA-512 URI, or a URI in another case, as that algorithm, and not as a
    /// lower one. A response signed with a weaker algorithm than the minimum fails the signature validation.
    /// </summary>
    [Theory]
    [InlineData(SamlSigningAlgorithms.LegacySha384, SamlSigningAlgorithms.Sha256)]
    [InlineData(SamlSigningAlgorithms.LegacySha512, SamlSigningAlgorithms.Sha384)]
    [InlineData(Sha384UpperCase, SamlSigningAlgorithms.Sha256)]
    [InlineData(Sha512MixedCase, SamlSigningAlgorithms.Sha384)]
    public async Task AcsPost_MinimumInAnotherFormAndAssertionSignedWithAWeakerAlgorithm_FailsSignatureValidation(
        string minimum, string signingAlgorithm)
    {
        // Arrange
        var idpCertificate = Saml2AcsPostHarness.BuildIdpCertificate();
        using var arrangement = await Saml2AcsPostHarness.ArrangeAsync(
            BuildAssertion(), idpCertificate: idpCertificate, allowUnsolicitedResponse: true,
            minIncomingSigningAlgorithm: minimum);
        var responseXml = Saml2AcsPostHarness.BuildResponseXml(
            SignAssertion(idpCertificate, signingAlgorithm), includeSuccessStatus: true);

        // Act
        using var response = await Saml2AcsPostHarness.PostAcsAsync(
            arrangement.Client, arrangement.OrganizationId, responseXml, includeSchemeQuery: true);

        // Assert
        var (detail, details) = await ReadExceptionAsync(response);
        Assert.Contains(WeakerThanMinimumMessage, detail);
        Assert.Contains("ValidateSignature", details);
    }

    /// <summary>
    /// Reads the message and the stack of the unhandled exception from the problem details body.
    /// </summary>
    private static async Task<(string Detail, string Details)> ReadExceptionAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = problem.RootElement;
        return (root.GetProperty("detail").GetString()!,
            root.GetProperty("exception").GetProperty("details").GetString()!);
    }

    private static string BuildAssertion() =>
        "<saml:Assertion xmlns:saml=\"urn:oasis:names:tc:SAML:2.0:assertion\" ID=\"_assertion\" " +
        "Version=\"2.0\" IssueInstant=\"2026-01-01T00:00:00Z\">" +
        $"<saml:Issuer>{Saml2AcsPostHarness.IdpEntityId}</saml:Issuer>" +
        "<saml:Subject>" +
        "<saml:NameID Format=\"urn:oasis:names:tc:SAML:1.1:nameid-format:emailAddress\">" +
        "user@test.com</saml:NameID>" +
        "</saml:Subject>" +
        "</saml:Assertion>";

    private static string SignAssertion(X509Certificate2 signingCertificate, string signingAlgorithm)
    {
        var document = XmlHelpers.XmlDocumentFromString(BuildAssertion());
        document.DocumentElement!.Sign(signingCertificate, includeKeyInfo: false, signingAlgorithm);
        return document.DocumentElement!.OuterXml;
    }
}
