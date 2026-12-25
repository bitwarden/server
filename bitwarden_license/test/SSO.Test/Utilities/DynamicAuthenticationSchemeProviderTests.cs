using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Encodings.Web;
using System.Web;
using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models.Data;
using Bit.Core.Auth.Repositories;
using Bit.Core.Business.Sso;
using Bit.Core.Sso;
using Bit.Core.Utilities;
using Bit.Sso.Models;
using Bit.Sso.Utilities;
using Bit.Sso.Utilities.Saml2;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Bit.Test.Common.Helpers;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using Sustainsys.Saml2;
using Sustainsys.Saml2.AspNetCore2;
using Sustainsys.Saml2.Metadata;

namespace Bit.SSO.Test.Utilities;

public class DynamicAuthenticationSchemeProviderTests
{
    private const string _authority = "https://idp.example.com";
    private const string _sha256UpperCase = "HTTP://WWW.W3.ORG/2001/04/XMLDSIG-MORE#RSA-SHA256";
    private const string _sha512MixedCase = "http://www.w3.org/2001/04/xmldsig-more#RSA-SHA512";
    private const string _sha1UpperCase = "HTTP://WWW.W3.ORG/2000/09/XMLDSIG#RSA-SHA1";
    private const string _notAnAlgorithm = "not-an-algorithm";
    private const string _typeName = "Example.Payload.Marker, Example.Payload";

    [Fact]
    public void OnMetadataCreated_NonSigningKeyExists_AddsAcceptedAlgorithmsInOrder()
    {
        var keyDescriptor = new KeyDescriptor { Use = KeyType.Unspecified };
        var entityDescriptor = BuildEntityDescriptor(keyDescriptor);

        DynamicAuthenticationSchemeProvider.OnMetadataCreated(entityDescriptor, null!);

        Assert.Equal(
            Saml2KeyTransportEncryptionAlgorithms.Accepted,
            keyDescriptor.EncryptionMethods.Select(m => m.Algorithm.ToString()));
    }

    [Fact]
    public void OnMetadataCreated_NonSigningKeyExists_AddsAlgorithmsInDocumentedLiteralOrder()
    {
        var keyDescriptor = new KeyDescriptor { Use = KeyType.Unspecified };
        var entityDescriptor = BuildEntityDescriptor(keyDescriptor);

        DynamicAuthenticationSchemeProvider.OnMetadataCreated(entityDescriptor, null!);

        // rsa-oaep-mgf1p must come first; IdPs generally choose the first advertised method.
        Assert.Equal(
            new[]
            {
                "http://www.w3.org/2001/04/xmlenc#rsa-oaep-mgf1p",
                "http://www.w3.org/2009/xmlenc11#rsa-oaep",
            },
            keyDescriptor.EncryptionMethods.Select(m => m.Algorithm.ToString()));
    }

    [Fact]
    public void OnMetadataCreated_OnlySigningKeyExists_AddsNoEncryptionMethods()
    {
        var signingKey = new KeyDescriptor { Use = KeyType.Signing };
        var entityDescriptor = BuildEntityDescriptor(signingKey);

        DynamicAuthenticationSchemeProvider.OnMetadataCreated(entityDescriptor, null!);

        Assert.Empty(signingKey.EncryptionMethods);
    }

    [Fact]
    public void OnMetadataCreated_NoSpSsoDescriptor_DoesNotThrow()
    {
        var entityDescriptor = new EntityDescriptor();

        var exception = Record.Exception(() =>
            DynamicAuthenticationSchemeProvider.OnMetadataCreated(entityDescriptor, null!));

        Assert.Null(exception);
    }

    [Fact]
    public void OnMetadataCreated_MultipleNonSigningKeys_AllKeysGetMethods()
    {
        var firstKey = new KeyDescriptor { Use = KeyType.Encryption };
        var secondKey = new KeyDescriptor { Use = KeyType.Unspecified };
        var spSsoDescriptor = new SpSsoDescriptor();
        spSsoDescriptor.Keys.Add(firstKey);
        spSsoDescriptor.Keys.Add(secondKey);
        var entityDescriptor = new EntityDescriptor();
        entityDescriptor.RoleDescriptors.Add(spSsoDescriptor);

        DynamicAuthenticationSchemeProvider.OnMetadataCreated(entityDescriptor, null!);

        Assert.Equal(
            Saml2KeyTransportEncryptionAlgorithms.Accepted,
            firstKey.EncryptionMethods.Select(m => m.Algorithm.ToString()));
        Assert.Equal(
            Saml2KeyTransportEncryptionAlgorithms.Accepted,
            secondKey.EncryptionMethods.Select(m => m.Algorithm.ToString()));
    }

    [Theory, BitAutoData]
    public async Task GetSchemeAsync_Saml2Config_WiresUpMetadataCreatedNotification(
        Guid organizationId,
        SutProvider<DynamicAuthenticationSchemeProvider> sutProvider)
    {
        sutProvider.SetDependency<IOptions<AuthenticationOptions>>(
            Options.Create(new AuthenticationOptions()));
        sutProvider.SetDependency<IOptionsMonitorCache<Saml2Options>>(
            Substitute.For<IExtendedOptionsMonitorCache<Saml2Options>>());
        sutProvider.SetDependency<IOptionsMonitorCache<OpenIdConnectOptions>>(
            Substitute.For<IExtendedOptionsMonitorCache<OpenIdConnectOptions>>());
        sutProvider.SetDependency(new SamlEnvironment());
        sutProvider.Create();

        using var idpSigningKey = RSA.Create(2048);
        var now = DateTimeOffset.UtcNow;
        using var idpSigningCertificate = new CertificateRequest(
            "CN=Test IdP signing certificate", idpSigningKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(now, now.AddDays(365));

        var ssoConfig = new SsoConfig { OrganizationId = organizationId, Enabled = true };
        ssoConfig.SetData(new SsoConfigurationData
        {
            ConfigType = SsoType.Saml2,
            IdpEntityId = "https://idp.example.com",
            IdpSingleSignOnServiceUrl = "https://idp.example.com/sso",
            IdpX509PublicCert = CoreHelpers.Base64UrlEncode(idpSigningCertificate.RawData),
        });
        sutProvider.GetDependency<ISsoConfigRepository>()
            .GetByOrganizationIdAsync(organizationId)
            .Returns(ssoConfig);

        var scheme = await sutProvider.Sut.GetSchemeAsync(organizationId.ToString());

        var saml2Options = Assert.IsType<Saml2Options>(((DynamicAuthenticationScheme)scheme).Options);
        Assert.Contains(
            saml2Options.Notifications.MetadataCreated.GetInvocationList(),
            d => d.Method.Name == nameof(DynamicAuthenticationSchemeProvider.OnMetadataCreated));
    }

    [Theory, BitAutoData]
    public async Task GetSchemeAsync_Saml2Config_UsesTheServiceCertificatesFromSamlEnvironmentInOrder(
        Guid organizationId,
        SutProvider<DynamicAuthenticationSchemeProvider> sutProvider)
    {
        using var signingCertificate = TestCertificates.Create("CN=Test SP signing certificate");
        using var encryptionCertificate = TestCertificates.Create("CN=Test SP encryption certificate");
        using var stagedSigningCertificate = TestCertificates.Create("CN=Test SP staged signing certificate");
        var samlEnvironment = new SamlEnvironment();
        samlEnvironment.ServiceCertificates.Add(new ServiceCertificate
        {
            Certificate = signingCertificate,
            Use = CertificateUse.Signing,
            Status = CertificateStatus.Current,
        });
        samlEnvironment.ServiceCertificates.Add(new ServiceCertificate
        {
            Certificate = encryptionCertificate,
            Use = CertificateUse.Encryption,
            Status = CertificateStatus.Current,
        });
        samlEnvironment.ServiceCertificates.Add(new ServiceCertificate
        {
            Certificate = stagedSigningCertificate,
            Use = CertificateUse.Signing,
            Status = CertificateStatus.Future,
        });

        sutProvider.SetDependency<IOptions<AuthenticationOptions>>(
            Options.Create(new AuthenticationOptions()));
        sutProvider.SetDependency<IOptionsMonitorCache<Saml2Options>>(
            Substitute.For<IExtendedOptionsMonitorCache<Saml2Options>>());
        sutProvider.SetDependency<IOptionsMonitorCache<OpenIdConnectOptions>>(
            Substitute.For<IExtendedOptionsMonitorCache<OpenIdConnectOptions>>());
        sutProvider.SetDependency(samlEnvironment);
        sutProvider.Create();

        using var idpSigningCertificate = TestCertificates.Create("CN=Test IdP signing certificate");
        var ssoConfig = new SsoConfig { OrganizationId = organizationId, Enabled = true };
        ssoConfig.SetData(new SsoConfigurationData
        {
            ConfigType = SsoType.Saml2,
            IdpEntityId = "https://idp.example.com",
            IdpSingleSignOnServiceUrl = "https://idp.example.com/sso",
            IdpX509PublicCert = CoreHelpers.Base64UrlEncode(idpSigningCertificate.RawData),
        });
        sutProvider.GetDependency<ISsoConfigRepository>()
            .GetByOrganizationIdAsync(organizationId)
            .Returns(ssoConfig);

        var scheme = await sutProvider.Sut.GetSchemeAsync(organizationId.ToString());

        var saml2Options = Assert.IsType<Saml2Options>(((DynamicAuthenticationScheme)scheme).Options);
        Assert.Equal(
            [
                (signingCertificate.Thumbprint, CertificateUse.Signing, CertificateStatus.Current),
                (encryptionCertificate.Thumbprint, CertificateUse.Encryption, CertificateStatus.Current),
                (stagedSigningCertificate.Thumbprint, CertificateUse.Signing, CertificateStatus.Future),
            ],
            saml2Options.SPOptions.ServiceCertificates.Select(c => (c.Certificate.Thumbprint, c.Use, c.Status)));
    }

    [Theory, BitAutoData]
    public async Task GetSchemeAsync_OidcConfig_UsesTheSsrfProtectedBackchannel(
        Guid organizationId,
        SutProvider<DynamicAuthenticationSchemeProvider> sutProvider)
    {
        // Authority and MetadataAddress are organization-controlled, and the discovery fetch is
        // reachable without authentication via /sso/prevalidate. Leaving BackchannelHttpHandler
        // unset makes the framework build an unguarded client, which is the SSRF sink this pins
        // shut.
        var handler = ArrangeOidcScheme(sutProvider, organizationId);

        var scheme = await sutProvider.Sut.GetSchemeAsync(organizationId.ToString());

        var oidcOptions = Assert.IsType<OpenIdConnectOptions>(((DynamicAuthenticationScheme)scheme).Options);
        Assert.Same(handler, oidcOptions.BackchannelHttpHandler);
    }

    [Theory, BitAutoData]
    public async Task GetSchemeAsync_OidcConfig_FrameworkBuildsTheBackchannelWithItsDefaults(
        Guid organizationId,
        SutProvider<DynamicAuthenticationSchemeProvider> sutProvider)
    {
        // Only the handler is supplied, so post-configure still builds the HttpClient and applies
        // its own timeout, buffer limit and user agent.
        ArrangeOidcScheme(sutProvider, organizationId);

        var scheme = await sutProvider.Sut.GetSchemeAsync(organizationId.ToString());

        var oidcOptions = Assert.IsType<OpenIdConnectOptions>(((DynamicAuthenticationScheme)scheme).Options);
        Assert.NotNull(oidcOptions.Backchannel);
        Assert.Equal(oidcOptions.BackchannelTimeout, oidcOptions.Backchannel.Timeout);
        Assert.Equal(1024 * 1024 * 10, oidcOptions.Backchannel.MaxResponseContentBufferSize);
        Assert.Equal(
            "Microsoft ASP.NET Core OpenIdConnect handler",
            oidcOptions.Backchannel.DefaultRequestHeaders.UserAgent.ToString());
    }

    [Theory, BitAutoData]
    public async Task Validate_OidcConfig_FetchesMetadataThroughTheBackchannel(
        Guid organizationId,
        SutProvider<DynamicAuthenticationSchemeProvider> sutProvider)
    {
        var handler = ArrangeOidcScheme(sutProvider, organizationId);

        var scheme = (IDynamicAuthenticationScheme)await sutProvider.Sut.GetSchemeAsync(organizationId.ToString());

        // The canned 404 makes discovery fail; what matters is which client carried the request.
        await Assert.ThrowsAsync<Exception>(scheme.Validate);

        Assert.Contains(new Uri($"{_authority}/.well-known/openid-configuration"), handler.Requests);
    }

    [Theory, BitAutoData]
    public async Task GetSchemeAsync_OidcConfig_RequiresHttpsMetadata(
        Guid organizationId,
        SutProvider<DynamicAuthenticationSchemeProvider> sutProvider)
    {
        // Bounds the sink to HTTPS targets, keeping plain-HTTP internal endpoints out of reach.
        ArrangeOidcScheme(sutProvider, organizationId);

        var scheme = await sutProvider.Sut.GetSchemeAsync(organizationId.ToString());

        var oidcOptions = Assert.IsType<OpenIdConnectOptions>(((DynamicAuthenticationScheme)scheme).Options);
        Assert.True(oidcOptions.RequireHttpsMetadata);
    }

    [Theory]
    [BitAutoData("form_post", """["query","form_post"]""", null)]
    [BitAutoData("query", """["query","fragment"]""", null)]
    [BitAutoData("query", """["query","fragment"]""", "acr-1 acr-2")]
    [BitAutoData("form_post", """["fragment"]""", null)]
    [BitAutoData("form_post", null, null)]
    public async Task ChallengeAsync_OidcConfig_SendsExpectedResponseModeAndConfiguredAcrValues(
        string expectedResponseMode,
        string? responseModesSupported,
        string? acrValues,
        Guid organizationId,
        SutProvider<DynamicAuthenticationSchemeProvider> sutProvider)
    {
        var responseModesField = responseModesSupported == null
            ? ""
            : $", \"response_modes_supported\": {responseModesSupported}";
        var discoveryDocument = $$"""{ "authorization_endpoint": "{{_authority}}/authorize"{{responseModesField}} }""";
        ArrangeOidcScheme(sutProvider, organizationId, discoveryDocument, acrValues);

        var redirect = await ChallengeOidcSchemeAsync(sutProvider, organizationId);

        var query = HttpUtility.ParseQueryString(redirect.Query);
        Assert.Equal(expectedResponseMode, query["response_mode"]);
        Assert.Equal(acrValues, query["acr_values"]);
    }

    [Theory, BitAutoData]
    public async Task ChallengeAsync_OidcConfigWithFailingDiscovery_Throws(
        Guid organizationId,
        SutProvider<DynamicAuthenticationSchemeProvider> sutProvider)
    {
        ArrangeOidcScheme(sutProvider, organizationId);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => ChallengeOidcSchemeAsync(sutProvider, organizationId));

        // The framework's "unable to obtain configuration" error, raised before it builds a redirect.
        Assert.StartsWith("IDX20803", exception.Message);
    }

    // Uses the real framework handler, so these tests cover the redirect it sends.
    private static async Task<Uri> ChallengeOidcSchemeAsync(
        SutProvider<DynamicAuthenticationSchemeProvider> sutProvider,
        Guid organizationId)
    {
        var scheme = await sutProvider.Sut.GetSchemeAsync(organizationId.ToString());
        var oidcOptions = Assert.IsType<OpenIdConnectOptions>(((DynamicAuthenticationScheme)scheme).Options);
        // The real formatter needs a distributed cache, which these tests do not cover.
        oidcOptions.StateDataFormat = Substitute.For<ISecureDataFormat<AuthenticationProperties>>();
        var optionsMonitor = Substitute.For<IOptionsMonitor<OpenIdConnectOptions>>();
        optionsMonitor.Get(scheme.Name).Returns(oidcOptions);
        var handler = new OpenIdConnectHandler(
            optionsMonitor, Substitute.For<ILoggerFactory>(), HtmlEncoder.Default, UrlEncoder.Default);
        var context = new DefaultHttpContext();

        await handler.InitializeAsync(scheme, context);
        await handler.ChallengeAsync(new AuthenticationProperties());

        return new Uri(context.Response.Headers.Location.ToString());
    }

    private class RecordingHandler(string? discoveryDocument) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(discoveryDocument == null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(discoveryDocument) });
        }
    }

    private static RecordingHandler ArrangeOidcScheme(
        SutProvider<DynamicAuthenticationSchemeProvider> sutProvider,
        Guid organizationId,
        string? discoveryDocument = null,
        string? acrValues = null)
    {
        var handler = new RecordingHandler(discoveryDocument);
        var httpMessageHandlerFactory = Substitute.For<IHttpMessageHandlerFactory>();
        httpMessageHandlerFactory
            .CreateHandler(DynamicAuthenticationSchemeProvider.OidcBackchannelHttpClientName)
            .Returns(handler);

        sutProvider.SetDependency<IOptions<AuthenticationOptions>>(
            Options.Create(new AuthenticationOptions()));
        sutProvider.SetDependency<IOptionsMonitorCache<Saml2Options>>(
            Substitute.For<IExtendedOptionsMonitorCache<Saml2Options>>());
        sutProvider.SetDependency<IOptionsMonitorCache<OpenIdConnectOptions>>(
            new ExtendedOptionsMonitorCache<OpenIdConnectOptions>());
        // The real post-configure runs so these tests also cover the framework wrapping our
        // handler in its Backchannel and building the ConfigurationManager on top of it.
        sutProvider.SetDependency<IPostConfigureOptions<OpenIdConnectOptions>>(
            new OpenIdConnectPostConfigureOptions(
                DataProtectionProvider.Create(nameof(DynamicAuthenticationSchemeProviderTests))));
        sutProvider.SetDependency(httpMessageHandlerFactory);
        sutProvider.SetDependency(new SamlEnvironment());
        sutProvider.Create();

        var ssoConfig = new SsoConfig { OrganizationId = organizationId, Enabled = true };
        ssoConfig.SetData(new SsoConfigurationData
        {
            ConfigType = SsoType.OpenIdConnect,
            Authority = _authority,
            ClientId = "client-id",
            ClientSecret = "client-secret",
            AcrValues = acrValues,
        });
        sutProvider.GetDependency<ISsoConfigRepository>()
            .GetByOrganizationIdAsync(organizationId)
            .Returns(ssoConfig);

        return handler;
    }

    [Theory]
    [BitAutoData(SamlSigningAlgorithms.Sha256)]
    [BitAutoData(SamlSigningAlgorithms.Sha384)]
    [BitAutoData(SamlSigningAlgorithms.Sha512)]
    [BitAutoData(SamlSigningAlgorithms.Sha1)]
    [BitAutoData(SamlSigningAlgorithms.LegacySha384)]
    [BitAutoData(SamlSigningAlgorithms.LegacySha512)]
    public async Task GetSchemeAsync_Saml2ConfigWithKnownOutboundSigningAlgorithm_UsesItAsStored(
        string algorithm,
        Guid organizationId,
        SutProvider<DynamicAuthenticationSchemeProvider> sutProvider)
    {
        var options = await GetSaml2OptionsAsync(sutProvider, organizationId, data =>
        {
            data.SpOutboundSigningAlgorithm = algorithm;
            data.IdpOutboundSigningAlgorithm = algorithm;
        });

        Assert.Equal(algorithm, options.SPOptions.OutboundSigningAlgorithm);
        Assert.Equal(algorithm, options.IdentityProviders.Default.OutboundSigningAlgorithm);
    }

    /// <summary>
    /// A stored algorithm URI in another case is the same algorithm. Both fields use the URI as the XML signature
    /// standard defines it, because Sustainsys.Saml2 does not accept other cases on every binding.
    /// </summary>
    [Theory]
    [BitAutoData(_sha256UpperCase, SamlSigningAlgorithms.Sha256)]
    [BitAutoData(_sha512MixedCase, SamlSigningAlgorithms.Sha512)]
    [BitAutoData(_sha1UpperCase, SamlSigningAlgorithms.Sha1)]
    public async Task GetSchemeAsync_Saml2ConfigWithKnownOutboundSigningAlgorithmInAnotherCase_UsesTheDefinedUri(
        string algorithm,
        string expected,
        Guid organizationId,
        SutProvider<DynamicAuthenticationSchemeProvider> sutProvider)
    {
        var options = await GetSaml2OptionsAsync(sutProvider, organizationId, data =>
        {
            data.SpOutboundSigningAlgorithm = algorithm;
            data.IdpOutboundSigningAlgorithm = algorithm;
        });

        Assert.Equal(expected, options.SPOptions.OutboundSigningAlgorithm);
        Assert.Equal(expected, options.IdentityProviders.Default.OutboundSigningAlgorithm);
        AssertNoWarningLogged(sutProvider);
    }

    [Theory]
    [BitAutoData(_typeName, true)]
    [BitAutoData(_typeName, false)]
    [BitAutoData(_notAnAlgorithm, true)]
    [BitAutoData(_notAnAlgorithm, false)]
    [BitAutoData(" " + SamlSigningAlgorithms.Sha256, true)]
    [BitAutoData(" " + SamlSigningAlgorithms.Sha256, false)]
    public async Task GetSchemeAsync_Saml2ConfigWithUnsupportedOutboundSigningAlgorithm_UsesNoStoredOrKnownAlgorithm(
        string value,
        bool setOnIdp,
        Guid organizationId,
        SutProvider<DynamicAuthenticationSchemeProvider> sutProvider)
    {
        var options = await GetSaml2OptionsAsync(sutProvider, organizationId, data =>
        {
            data.SpOutboundSigningAlgorithm = setOnIdp ? SamlSigningAlgorithms.Sha256 : value;
            data.IdpOutboundSigningAlgorithm = setOnIdp ? value : SamlSigningAlgorithms.Sha256;
        });

        var used = setOnIdp
            ? options.IdentityProviders.Default.OutboundSigningAlgorithm
            : options.SPOptions.OutboundSigningAlgorithm;
        Assert.NotEqual(value, used);
        Assert.False(SamlSigningAlgorithms.IsKnown(used));
    }

    [Theory, BitAutoData]
    public async Task GetSchemeAsync_Saml2ConfigWithoutIdpOutboundSigningAlgorithm_IdpUsesSpAlgorithm(
        Guid organizationId,
        SutProvider<DynamicAuthenticationSchemeProvider> sutProvider)
    {
        var options = await GetSaml2OptionsAsync(sutProvider, organizationId, data =>
        {
            data.SpOutboundSigningAlgorithm = SamlSigningAlgorithms.Sha384;
            data.IdpOutboundSigningAlgorithm = null;
        });

        Assert.Equal(SamlSigningAlgorithms.Sha384, options.IdentityProviders.Default.OutboundSigningAlgorithm);
    }

    [Theory, BitAutoData]
    public async Task GetSchemeAsync_Saml2ConfigWithUnsupportedSpAlgorithmAndNoIdpAlgorithm_IdpUsesNoStoredOrKnownAlgorithm(
        Guid organizationId,
        SutProvider<DynamicAuthenticationSchemeProvider> sutProvider)
    {
        var options = await GetSaml2OptionsAsync(sutProvider, organizationId, data =>
        {
            data.SpOutboundSigningAlgorithm = _typeName;
            data.IdpOutboundSigningAlgorithm = null;
        });

        var used = options.IdentityProviders.Default.OutboundSigningAlgorithm;
        Assert.NotEqual(_typeName, used);
        Assert.False(SamlSigningAlgorithms.IsKnown(used));
    }

    /// <summary>
    /// An unsupported outbound signing algorithm logs one warning that names the setting and the scheme. The
    /// warning does not hold the value, because the value is free text that an organization admin saved, and logs
    /// must not hold SSO configuration content.
    /// </summary>
    [Theory]
    [BitAutoData(true)]
    [BitAutoData(false)]
    public async Task GetSchemeAsync_Saml2ConfigWithUnsupportedOutboundSigningAlgorithm_LogsWarningWithoutTheValue(
        bool setOnIdp,
        Guid organizationId,
        SutProvider<DynamicAuthenticationSchemeProvider> sutProvider)
    {
        var settingName = setOnIdp
            ? nameof(SsoConfigurationData.IdpOutboundSigningAlgorithm)
            : nameof(SsoConfigurationData.SpOutboundSigningAlgorithm);

        await GetSaml2OptionsAsync(sutProvider, organizationId, data =>
        {
            data.SpOutboundSigningAlgorithm = setOnIdp ? SamlSigningAlgorithms.Sha256 : _notAnAlgorithm;
            data.IdpOutboundSigningAlgorithm = setOnIdp ? _notAnAlgorithm : SamlSigningAlgorithms.Sha256;
        });

        var logger = sutProvider.GetDependency<ILogger<DynamicAuthenticationSchemeProvider>>();
        logger.Received(1).Log(
            LogLevel.Warning,
            Arg.Any<EventId>(),
            Arg.Is<object>(o => o.ToString()!.Contains(settingName) && o.ToString()!.Contains(organizationId.ToString())),
            Arg.Any<Exception?>(),
            Arg.Any<Func<object, Exception?, string>>());
        Assert.DoesNotContain(
            logger.ReceivedCalls(),
            call => call.GetArguments().Any(argument => argument?.ToString()?.Contains(_notAnAlgorithm) == true));
    }

    [Theory, BitAutoData]
    public async Task GetSchemeAsync_Saml2ConfigWithKnownOutboundSigningAlgorithms_LogsNoWarning(
        Guid organizationId,
        SutProvider<DynamicAuthenticationSchemeProvider> sutProvider)
    {
        await GetSaml2OptionsAsync(sutProvider, organizationId, data =>
        {
            data.SpOutboundSigningAlgorithm = SamlSigningAlgorithms.Sha256;
            data.IdpOutboundSigningAlgorithm = SamlSigningAlgorithms.Sha512;
        });

        AssertNoWarningLogged(sutProvider);
    }

    [Theory, BitAutoData]
    public async Task GetSchemeAsync_Saml2ConfigWithoutOutboundSigningAlgorithms_UsesSha256(
        Guid organizationId,
        SutProvider<DynamicAuthenticationSchemeProvider> sutProvider)
    {
        var options = await GetSaml2OptionsAsync(sutProvider, organizationId, data =>
        {
            data.SpOutboundSigningAlgorithm = null;
            data.IdpOutboundSigningAlgorithm = null;
        });

        Assert.Equal(SamlSigningAlgorithms.Sha256, options.SPOptions.OutboundSigningAlgorithm);
        Assert.Equal(SamlSigningAlgorithms.Sha256, options.IdentityProviders.Default.OutboundSigningAlgorithm);
    }

    /// <summary>
    /// A saved configuration can hold an empty identity provider outbound signing algorithm, which means "not set".
    /// The identity provider then uses the service provider algorithm. The empty value is not replaced and logs no
    /// warning, because a replaced value makes signing fail.
    /// </summary>
    [Theory]
    [BitAutoData("")]
    [BitAutoData(" ")]
    public async Task GetSchemeAsync_Saml2ConfigWithEmptyIdpOutboundSigningAlgorithm_IdpUsesSpAlgorithm(
        string value,
        Guid organizationId,
        SutProvider<DynamicAuthenticationSchemeProvider> sutProvider)
    {
        var options = await GetSaml2OptionsAsync(sutProvider, organizationId, data =>
        {
            data.SpOutboundSigningAlgorithm = SamlSigningAlgorithms.Sha384;
            data.IdpOutboundSigningAlgorithm = value;
        });

        Assert.Equal(SamlSigningAlgorithms.Sha384, options.IdentityProviders.Default.OutboundSigningAlgorithm);
        AssertNoWarningLogged(sutProvider);
    }

    /// <summary>
    /// A saved configuration can hold an empty service provider outbound signing algorithm, which means "not set".
    /// Both settings then use SHA-256, the default. The empty value is not replaced and logs no warning, because a
    /// replaced value makes signing fail.
    /// </summary>
    [Theory]
    [BitAutoData("")]
    [BitAutoData(" ")]
    public async Task GetSchemeAsync_Saml2ConfigWithEmptySpOutboundSigningAlgorithm_UsesSha256(
        string value,
        Guid organizationId,
        SutProvider<DynamicAuthenticationSchemeProvider> sutProvider)
    {
        var options = await GetSaml2OptionsAsync(sutProvider, organizationId, data =>
        {
            data.SpOutboundSigningAlgorithm = value;
            data.IdpOutboundSigningAlgorithm = null;
        });

        Assert.Equal(SamlSigningAlgorithms.Sha256, options.SPOptions.OutboundSigningAlgorithm);
        Assert.Equal(SamlSigningAlgorithms.Sha256, options.IdentityProviders.Default.OutboundSigningAlgorithm);
        AssertNoWarningLogged(sutProvider);
    }

    /// <summary>
    /// Builds the SAML 2.0 scheme for an organization through the provider, and returns its options.
    /// </summary>
    private static async Task<Saml2Options> GetSaml2OptionsAsync(
        SutProvider<DynamicAuthenticationSchemeProvider> sutProvider,
        Guid organizationId,
        Action<SsoConfigurationData> configure)
    {
        sutProvider.SetDependency<IOptions<AuthenticationOptions>>(
            Options.Create(new AuthenticationOptions()));
        sutProvider.SetDependency<IOptionsMonitorCache<Saml2Options>>(
            Substitute.For<IExtendedOptionsMonitorCache<Saml2Options>>());
        sutProvider.SetDependency<IOptionsMonitorCache<OpenIdConnectOptions>>(
            Substitute.For<IExtendedOptionsMonitorCache<OpenIdConnectOptions>>());
        sutProvider.SetDependency(new SamlEnvironment());
        sutProvider.Create();

        using var idpSigningKey = RSA.Create(2048);
        var now = DateTimeOffset.UtcNow;
        using var idpSigningCertificate = new CertificateRequest(
            "CN=Test IdP signing certificate", idpSigningKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(now, now.AddDays(365));

        var data = new SsoConfigurationData
        {
            ConfigType = SsoType.Saml2,
            IdpEntityId = "https://idp.example.com",
            IdpSingleSignOnServiceUrl = "https://idp.example.com/sso",
            IdpX509PublicCert = CoreHelpers.Base64UrlEncode(idpSigningCertificate.RawData),
        };
        configure(data);
        var ssoConfig = new SsoConfig { OrganizationId = organizationId, Enabled = true };
        ssoConfig.SetData(data);
        sutProvider.GetDependency<ISsoConfigRepository>()
            .GetByOrganizationIdAsync(organizationId)
            .Returns(ssoConfig);

        var scheme = await sutProvider.Sut.GetSchemeAsync(organizationId.ToString());

        return Assert.IsType<Saml2Options>(Assert.IsType<DynamicAuthenticationScheme>(scheme).Options);
    }

    private static void AssertNoWarningLogged(SutProvider<DynamicAuthenticationSchemeProvider> sutProvider) =>
        sutProvider.GetDependency<ILogger<DynamicAuthenticationSchemeProvider>>().DidNotReceive().Log(
            LogLevel.Warning,
            Arg.Any<EventId>(),
            Arg.Any<object>(),
            Arg.Any<Exception?>(),
            Arg.Any<Func<object, Exception?, string>>());

    private static EntityDescriptor BuildEntityDescriptor(KeyDescriptor keyDescriptor)
    {
        var spSsoDescriptor = new SpSsoDescriptor();
        spSsoDescriptor.Keys.Add(keyDescriptor);
        var entityDescriptor = new EntityDescriptor();
        entityDescriptor.RoleDescriptors.Add(spSsoDescriptor);
        return entityDescriptor;
    }
}
