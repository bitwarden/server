using System.Net;
using Bit.Api.Auth.Models.Request.Organizations;
using Bit.Api.IntegrationTest.Factories;
using Bit.Api.IntegrationTest.Helpers;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models.Data;
using Bit.Core.Auth.Repositories;
using Bit.Core.Billing.Services;
using Bit.Core.Models.Api;
using Bit.Core.Platform.Push;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Core.Sso;
using Xunit;
using IFeatureService = Bitwarden.Server.Sdk.Features.IFeatureService;

namespace Bit.Api.IntegrationTest.Auth.SsoSettings;

/// <summary>
/// An organization admin saves the SSO settings of the organization. The settings hold three SAML signing algorithm
/// fields, which SSO login uses to sign requests to the identity provider and to check its responses.
/// </summary>
public class SsoSettingsSigningAlgorithmTests : IClassFixture<ApiApplicationFactory>, IAsyncLifetime
{
    private const string NotAnAlgorithm = "not-an-algorithm";
    private const string TypeName = "Example.Payload.Marker, Example.Payload";
    private const string Sha256UpperCase = "HTTP://WWW.W3.ORG/2001/04/XMLDSIG-MORE#RSA-SHA256";
    private const string SpOutbound = nameof(SsoConfigurationDataRequest.SpOutboundSigningAlgorithm);
    private const string SpMinIncoming = nameof(SsoConfigurationDataRequest.SpMinIncomingSigningAlgorithm);
    private const string IdpOutbound = nameof(SsoConfigurationDataRequest.IdpOutboundSigningAlgorithm);

    private readonly HttpClient _client;
    private readonly ApiApplicationFactory _factory;
    private readonly LoginHelper _loginHelper;
    private readonly IOrganizationRepository _organizationRepository;
    private readonly ISsoConfigRepository _ssoConfigRepository;

    public SsoSettingsSigningAlgorithmTests(ApiApplicationFactory factory)
    {
        _factory = factory;
        _factory.SubstituteService<IPushNotificationService>(_ => { });
        _factory.SubstituteService<IFeatureService>(_ => { });
        _factory.SubstituteService<IStripeSyncService>(_ => { });
        _factory.SubstituteService<IMailService>(_ => { });
        _client = factory.CreateClient();
        _loginHelper = new LoginHelper(_factory, _client);
        _organizationRepository = _factory.GetService<IOrganizationRepository>();
        _ssoConfigRepository = _factory.GetService<ISsoConfigRepository>();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        _client.Dispose();
        return Task.CompletedTask;
    }

    /// <summary>
    /// The Admin Console offers SHA-256, SHA-384, and SHA-512. The save also accepts SHA-1 and an empty value, so
    /// every config that organizations hold today still saves.
    /// </summary>
    [Theory]
    [InlineData(SamlSigningAlgorithms.Sha256)]
    [InlineData(SamlSigningAlgorithms.Sha384)]
    [InlineData(SamlSigningAlgorithms.Sha512)]
    [InlineData(SamlSigningAlgorithms.Sha1)]
    [InlineData("")]
    public async Task SaveSaml_SupportedAlgorithm_StoresIt(string algorithm)
    {
        // Arrange
        var organizationId = await ArrangeOrganizationAsync();
        var data = CreateSamlData(algorithm);

        // Act
        using var response = await PostSsoAsync(organizationId, data);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stored = await GetStoredDataAsync(organizationId);
        Assert.Equal(algorithm, stored.SpOutboundSigningAlgorithm);
        Assert.Equal(algorithm, stored.SpMinIncomingSigningAlgorithm);
        Assert.Equal(algorithm, stored.IdpOutboundSigningAlgorithm);
    }

    /// <summary>
    /// Older web clients saved SHA-384 and SHA-512 with a URI that SSO login does not use. When an admin saves the
    /// settings again, the save stores the URI of the same algorithm. A URI in another case becomes the defined case,
    /// because SSO login does not accept every form of the URI.
    /// </summary>
    [Theory]
    [InlineData(SamlSigningAlgorithms.LegacySha384, SamlSigningAlgorithms.Sha384)]
    [InlineData(SamlSigningAlgorithms.LegacySha512, SamlSigningAlgorithms.Sha512)]
    [InlineData(Sha256UpperCase, SamlSigningAlgorithms.Sha256)]
    public async Task SaveSaml_AlgorithmInAnotherForm_StoresTheUriAsDefined(string algorithm, string expected)
    {
        // Arrange
        var organizationId = await ArrangeOrganizationAsync();
        var data = CreateSamlData(algorithm);

        // Act
        using var response = await PostSsoAsync(organizationId, data);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stored = await GetStoredDataAsync(organizationId);
        Assert.Equal(expected, stored.SpOutboundSigningAlgorithm);
        Assert.Equal(expected, stored.SpMinIncomingSigningAlgorithm);
        Assert.Equal(expected, stored.IdpOutboundSigningAlgorithm);
    }

    /// <summary>
    /// The save rejects any other value in a SAML signing algorithm field, for every config type, because the save
    /// stores these fields for every config type. The error names the field, so the admin knows which field to fix.
    /// </summary>
    [Theory]
    [InlineData(SsoType.Saml2, SpOutbound, NotAnAlgorithm)]
    [InlineData(SsoType.Saml2, SpMinIncoming, NotAnAlgorithm)]
    [InlineData(SsoType.Saml2, IdpOutbound, NotAnAlgorithm)]
    [InlineData(SsoType.Saml2, IdpOutbound, TypeName)]
    [InlineData(SsoType.OpenIdConnect, SpOutbound, NotAnAlgorithm)]
    [InlineData(SsoType.OpenIdConnect, SpMinIncoming, NotAnAlgorithm)]
    [InlineData(SsoType.OpenIdConnect, IdpOutbound, NotAnAlgorithm)]
    [InlineData(SsoType.OpenIdConnect, IdpOutbound, TypeName)]
    public async Task Save_UnsupportedAlgorithm_ReturnsBadRequestAndStoresNothing(
        SsoType configType, string field, string value)
    {
        // Arrange
        var organizationId = await ArrangeOrganizationAsync();
        var data = configType == SsoType.Saml2 ? CreateSamlData(SamlSigningAlgorithms.Sha256) : CreateOidcData();
        SetSamlSigningAlgorithm(data, field, value);

        // Act
        using var response = await PostSsoAsync(organizationId, data);

        // Assert
        await AssertFieldErrorAsync(response, field);
        Assert.Null(await _ssoConfigRepository.GetByOrganizationIdAsync(organizationId));
    }

    /// <summary>
    /// A rejected save leaves the stored settings unchanged, so SSO login keeps working with them.
    /// </summary>
    [Fact]
    public async Task SaveSaml_UnsupportedAlgorithmWithStoredSettings_KeepsTheStoredSettings()
    {
        // Arrange
        var organizationId = await ArrangeOrganizationAsync();
        using (var firstSave = await PostSsoAsync(organizationId, CreateSamlData(SamlSigningAlgorithms.Sha384)))
        {
            Assert.Equal(HttpStatusCode.OK, firstSave.StatusCode);
        }
        var data = CreateSamlData(SamlSigningAlgorithms.Sha512);
        data.IdpOutboundSigningAlgorithm = NotAnAlgorithm;

        // Act
        using var response = await PostSsoAsync(organizationId, data);

        // Assert
        await AssertFieldErrorAsync(response, IdpOutbound);
        var stored = await GetStoredDataAsync(organizationId);
        Assert.Equal(SamlSigningAlgorithms.Sha384, stored.SpOutboundSigningAlgorithm);
        Assert.Equal(SamlSigningAlgorithms.Sha384, stored.SpMinIncomingSigningAlgorithm);
        Assert.Equal(SamlSigningAlgorithms.Sha384, stored.IdpOutboundSigningAlgorithm);
    }

    /// <summary>
    /// The Admin Console does not send the SAML fields with an OIDC config. That save is not changed: the service
    /// provider outbound signing algorithm gets the default, and the other fields stay empty.
    /// </summary>
    [Fact]
    public async Task SaveOidc_WithoutSamlFields_Saves()
    {
        // Arrange
        var organizationId = await ArrangeOrganizationAsync();

        // Act
        using var response = await PostSsoAsync(organizationId, CreateOidcData());

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stored = await GetStoredDataAsync(organizationId);
        Assert.Equal(SamlSigningAlgorithms.Default, stored.SpOutboundSigningAlgorithm);
        Assert.Null(stored.SpMinIncomingSigningAlgorithm);
        Assert.Null(stored.IdpOutboundSigningAlgorithm);
    }

    /// <summary>
    /// Creates an SSO organization with no SSO settings and authenticates the client as its owner.
    /// </summary>
    private async Task<Guid> ArrangeOrganizationAsync()
    {
        var ownerEmail = $"owner-{Guid.NewGuid()}@bitwarden.com";
        await _factory.LoginWithNewAccount(ownerEmail);
        var (organization, _) = await OrganizationTestHelpers.SignUpAsync(_factory,
            ownerEmail: ownerEmail,
            name: "SSO Settings Org");
        organization.UseSso = true;
        await _organizationRepository.ReplaceAsync(organization);
        await _loginHelper.LoginAsync(ownerEmail);
        return organization.Id;
    }

    private Task<HttpResponseMessage> PostSsoAsync(Guid organizationId, SsoConfigurationDataRequest data) =>
        _client.PostAsJsonAsync($"/organizations/{organizationId}/sso", new OrganizationSsoRequestModel
        {
            Enabled = true,
            Identifier = $"sso-{Guid.NewGuid()}",
            Data = data,
        });

    private async Task<SsoConfigurationData> GetStoredDataAsync(Guid organizationId)
    {
        var ssoConfig = await _ssoConfigRepository.GetByOrganizationIdAsync(organizationId);
        Assert.NotNull(ssoConfig);
        return ssoConfig.GetData();
    }

    private static async Task AssertFieldErrorAsync(HttpResponseMessage response, string field)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorResponseModel>();
        Assert.NotNull(error);
        var (key, messages) = Assert.Single(error.ValidationErrors);
        Assert.EndsWith(field, key);
        Assert.Equal($"{field} is not a supported SAML signing algorithm.", Assert.Single(messages));
    }

    private static SsoConfigurationDataRequest CreateSamlData(string algorithm) => new()
    {
        ConfigType = SsoType.Saml2,
        MemberDecryptionType = MemberDecryptionType.MasterPassword,
        IdpEntityId = "https://idp.example.com",
        IdpSingleSignOnServiceUrl = "https://idp.example.com/sso",
        SpOutboundSigningAlgorithm = algorithm,
        SpMinIncomingSigningAlgorithm = algorithm,
        IdpOutboundSigningAlgorithm = algorithm,
    };

    private static SsoConfigurationDataRequest CreateOidcData() => new()
    {
        ConfigType = SsoType.OpenIdConnect,
        MemberDecryptionType = MemberDecryptionType.MasterPassword,
        Authority = "https://idp.example.com",
        ClientId = "client-id",
        ClientSecret = "client-secret",
    };

    private static void SetSamlSigningAlgorithm(SsoConfigurationDataRequest data, string field, string value)
    {
        switch (field)
        {
            case SpOutbound:
                data.SpOutboundSigningAlgorithm = value;
                break;
            case SpMinIncoming:
                data.SpMinIncomingSigningAlgorithm = value;
                break;
            case IdpOutbound:
                data.IdpOutboundSigningAlgorithm = value;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(field));
        }
    }
}
