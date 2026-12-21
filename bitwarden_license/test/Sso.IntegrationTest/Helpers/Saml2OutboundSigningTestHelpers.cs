using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models.Data;
using Bit.Core.Utilities;
using Bit.Sso.Utilities;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Bit.Sso.IntegrationTest.Helpers;

/// <summary>
/// Seeds a SAML organization with outbound signing settings and builds a client that does not follow redirects,
/// so that tests can read the sign-in redirect and the metadata that the handler returns.
/// </summary>
public static class Saml2OutboundSigningTestHelpers
{
    public static string SignInUrl(Guid organizationId) =>
        $"{SsoConfigurationData.BuildSaml2ModulePath(null, organizationId.ToString())}/SignIn?scheme={organizationId}";

    public static string MetadataUrl(Guid organizationId) =>
        SsoConfigurationData.BuildSaml2ModulePath(null, organizationId.ToString());

    /// <summary>
    /// Seeds an organization whose identity provider uses the HTTP-Redirect binding and always gets
    /// signed AuthnRequests, applies <paramref name="configure"/>, and loads the organization scheme.
    /// </summary>
    public static async Task<Saml2OutboundSigningArrangement> ArrangeAsync(Action<SsoConfigurationData> configure)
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
        return new Saml2OutboundSigningArrangement(testData.Factory, organizationId, client);
    }
}

public sealed record Saml2OutboundSigningArrangement(
    SsoApplicationFactory Factory, Guid OrganizationId, HttpClient Client) : IDisposable
{
    public void Dispose()
    {
        Client.Dispose();
        Factory.Dispose();
    }
}
