using System.ComponentModel.DataAnnotations;
using Bit.Api.Auth.Models.Request.Organizations;
using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models.Data;
using Bit.Core.Services;
using Bit.Core.Sso;
using Microsoft.Extensions.Localization;
using NSubstitute;
using Xunit;

namespace Bit.Api.Test.Auth.Models.Request;

public class OrganizationSsoRequestModelTests
{
    [Fact]
    public void ToSsoConfig_WithOrganizationId_CreatesNewSsoConfig()
    {
        // Arrange
        var organizationId = Guid.NewGuid();
        var model = new OrganizationSsoRequestModel
        {
            Enabled = true,
            Identifier = "test-identifier",
            Data = new SsoConfigurationDataRequest
            {
                ConfigType = SsoType.OpenIdConnect,
                Authority = "https://example.com",
                ClientId = "test-client",
                ClientSecret = "test-secret"
            }
        };

        // Act
        var result = model.ToSsoConfig(organizationId);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(organizationId, result.OrganizationId);
        Assert.True(result.Enabled);
    }

    [Fact]
    public void ToSsoConfig_WithExistingConfig_UpdatesExistingConfig()
    {
        // Arrange
        var organizationId = Guid.NewGuid();
        var existingConfig = new SsoConfig
        {
            Id = 1,
            OrganizationId = organizationId,
            Enabled = false
        };

        var model = new OrganizationSsoRequestModel
        {
            Enabled = true,
            Identifier = "updated-identifier",
            Data = new SsoConfigurationDataRequest
            {
                ConfigType = SsoType.Saml2,
                IdpEntityId = "test-entity",
                IdpSingleSignOnServiceUrl = "https://sso.example.com"
            }
        };

        // Act
        var result = model.ToSsoConfig(existingConfig);

        // Assert
        Assert.Same(existingConfig, result);
        Assert.Equal(organizationId, result.OrganizationId);
        Assert.True(result.Enabled);
    }
}

public class SsoConfigurationDataRequestTests
{
    private const string SamlSigningAlgorithmValidationError = "SamlSigningAlgorithmValidationError";
    private const string Sha256UpperCase = "HTTP://WWW.W3.ORG/2001/04/XMLDSIG-MORE#RSA-SHA256";
    private const string LegacySha384UpperCase = "HTTP://WWW.W3.ORG/2000/09/XMLDSIG#RSA-SHA384";
    private const string OldFormSha256 = "http://www.w3.org/2000/09/xmldsig#rsa-sha256";
    private const string EcdsaSha256 = "http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha256";
    private const string NotAnAlgorithm = "not-an-algorithm";
    private const string TypeName = "Example.Payload.Marker, Example.Payload";

    private static readonly SsoType[] _configTypes = [SsoType.OpenIdConnect, SsoType.Saml2];

    private static readonly string[] _samlSigningAlgorithmFields =
    [
        nameof(SsoConfigurationDataRequest.SpOutboundSigningAlgorithm),
        nameof(SsoConfigurationDataRequest.SpMinIncomingSigningAlgorithm),
        nameof(SsoConfigurationDataRequest.IdpOutboundSigningAlgorithm),
    ];

    private static readonly string?[] _acceptedSamlSigningAlgorithms =
    [
        null,
        "",
        SamlSigningAlgorithms.Sha256,
        SamlSigningAlgorithms.Sha384,
        SamlSigningAlgorithms.Sha512,
        SamlSigningAlgorithms.Sha1,
        SamlSigningAlgorithms.LegacySha384,
        SamlSigningAlgorithms.LegacySha512,
        Sha256UpperCase,
        LegacySha384UpperCase,
    ];

    private static readonly string[] _unsupportedSamlSigningAlgorithms =
    [
        NotAnAlgorithm,
        TypeName,
        " ",
        " " + SamlSigningAlgorithms.Sha256,
        SamlSigningAlgorithms.Sha256 + " ",
        OldFormSha256,
        EcdsaSha256,
    ];

    private static readonly (string Value, string Expected)[] _storedSamlSigningAlgorithms =
    [
        ("", ""),
        (SamlSigningAlgorithms.Sha256, SamlSigningAlgorithms.Sha256),
        (SamlSigningAlgorithms.Sha384, SamlSigningAlgorithms.Sha384),
        (SamlSigningAlgorithms.Sha512, SamlSigningAlgorithms.Sha512),
        (SamlSigningAlgorithms.Sha1, SamlSigningAlgorithms.Sha1),
        (SamlSigningAlgorithms.LegacySha384, SamlSigningAlgorithms.Sha384),
        (SamlSigningAlgorithms.LegacySha512, SamlSigningAlgorithms.Sha512),
        (LegacySha384UpperCase, SamlSigningAlgorithms.Sha384),
        (Sha256UpperCase, SamlSigningAlgorithms.Sha256),
    ];

    public static TheoryData<SsoType, string, string?> AcceptedSamlSigningAlgorithmCases()
    {
        var data = new TheoryData<SsoType, string, string?>();
        foreach (var configType in _configTypes)
        {
            foreach (var field in _samlSigningAlgorithmFields)
            {
                foreach (var value in _acceptedSamlSigningAlgorithms)
                {
                    data.Add(configType, field, value);
                }
            }
        }
        return data;
    }

    public static TheoryData<SsoType, string, string> UnsupportedSamlSigningAlgorithmCases()
    {
        var data = new TheoryData<SsoType, string, string>();
        foreach (var configType in _configTypes)
        {
            foreach (var field in _samlSigningAlgorithmFields)
            {
                foreach (var value in _unsupportedSamlSigningAlgorithms)
                {
                    data.Add(configType, field, value);
                }
            }
        }
        return data;
    }

    public static TheoryData<string, string, string> StoredSamlSigningAlgorithmCases()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var field in _samlSigningAlgorithmFields)
        {
            foreach (var (value, expected) in _storedSamlSigningAlgorithms)
            {
                data.Add(field, value, expected);
            }
        }
        return data;
    }

    private readonly TestI18nService _i18nService;
    private readonly ValidationContext _validationContext;

    public SsoConfigurationDataRequestTests()
    {
        _i18nService = new TestI18nService();
        var serviceProvider = Substitute.For<IServiceProvider>();
        serviceProvider.GetService(typeof(II18nService)).Returns(_i18nService);
        _validationContext = new ValidationContext(new object(), serviceProvider, null);
    }

    [Fact]
    public void ToConfigurationData_MapsProperties()
    {
        // Arrange
        var model = new SsoConfigurationDataRequest
        {
            ConfigType = SsoType.OpenIdConnect,
            MemberDecryptionType = MemberDecryptionType.KeyConnector,
            Authority = "https://authority.example.com",
            ClientId = "test-client-id",
            ClientSecret = "test-client-secret",
            IdpX509PublicCert = "-----BEGIN CERTIFICATE-----\nMIIC...test\n-----END CERTIFICATE-----",
            SpOutboundSigningAlgorithm = null // Test default
        };

        // Act
        var result = model.ToConfigurationData();

        // Assert
        Assert.Equal(SsoType.OpenIdConnect, result.ConfigType);
        Assert.Equal(MemberDecryptionType.KeyConnector, result.MemberDecryptionType);
        Assert.Equal("https://authority.example.com", result.Authority);
        Assert.Equal("test-client-id", result.ClientId);
        Assert.Equal("test-client-secret", result.ClientSecret);
        Assert.Equal("MIIC...test", result.IdpX509PublicCert); // PEM headers stripped
        Assert.Equal(SamlSigningAlgorithms.Sha256, result.SpOutboundSigningAlgorithm); // Default applied
        Assert.Null(result.IdpArtifactResolutionServiceUrl); // Always null
    }

    [Fact]
    public void KeyConnectorEnabled_Setter_UpdatesMemberDecryptionType()
    {
        // Arrange
        var model = new SsoConfigurationDataRequest();

        // Act & Assert
#pragma warning disable CS0618 // Type or member is obsolete
        model.KeyConnectorEnabled = true;
        Assert.Equal(MemberDecryptionType.KeyConnector, model.MemberDecryptionType);

        model.KeyConnectorEnabled = false;
        Assert.Equal(MemberDecryptionType.MasterPassword, model.MemberDecryptionType);
#pragma warning restore CS0618 // Type or member is obsolete
    }

    // Validation Tests
    [Fact]
    public void Validate_OpenIdConnect_ValidData_NoErrors()
    {
        // Arrange
        var model = new SsoConfigurationDataRequest
        {
            ConfigType = SsoType.OpenIdConnect,
            Authority = "https://example.com",
            ClientId = "test-client",
            ClientSecret = "test-secret"
        };

        // Act
        var results = model.Validate(_validationContext).ToList();

        // Assert
        Assert.Empty(results);
    }

    [Theory]
    [InlineData("", "test-client", "test-secret", "AuthorityValidationError")]
    [InlineData("https://example.com", "", "test-secret", "ClientIdValidationError")]
    [InlineData("https://example.com", "test-client", "", "ClientSecretValidationError")]
    public void Validate_OpenIdConnect_MissingRequiredFields_ReturnsErrors(string authority, string clientId, string clientSecret, string expectedError)
    {
        // Arrange
        var model = new SsoConfigurationDataRequest
        {
            ConfigType = SsoType.OpenIdConnect,
            Authority = authority,
            ClientId = clientId,
            ClientSecret = clientSecret
        };

        // Act
        var results = model.Validate(_validationContext).ToList();

        // Assert
        Assert.Single(results);
        Assert.Equal(expectedError, results[0].ErrorMessage);
    }

    [Fact]
    public void Validate_Saml2_ValidData_NoErrors()
    {
        // Arrange
        var model = new SsoConfigurationDataRequest
        {
            ConfigType = SsoType.Saml2,
            IdpEntityId = "https://idp.example.com",
            IdpSingleSignOnServiceUrl = "https://sso.example.com",
            IdpSingleLogoutServiceUrl = "https://logout.example.com"
        };

        // Act
        var results = model.Validate(_validationContext).ToList();

        // Assert
        Assert.Empty(results);
    }

    [Theory]
    [InlineData("", "https://sso.example.com", "IdpEntityIdValidationError")]
    [InlineData("not-a-valid-uri", "", "IdpSingleSignOnServiceUrlValidationError")]
    public void Validate_Saml2_MissingRequiredFields_ReturnsErrors(string entityId, string signOnUrl, string expectedError)
    {
        // Arrange
        var model = new SsoConfigurationDataRequest
        {
            ConfigType = SsoType.Saml2,
            IdpEntityId = entityId,
            IdpSingleSignOnServiceUrl = signOnUrl
        };

        // Act
        var results = model.Validate(_validationContext).ToList();

        // Assert
        Assert.Contains(results, r => r.ErrorMessage == expectedError);
    }

    [Theory]
    [InlineData("not-a-url")]
    [InlineData("ftp://example.com")]
    [InlineData("https://example.com<script>")]
    [InlineData("https://example.com\"onclick")]
    public void Validate_Saml2_InvalidUrls_ReturnsErrors(string invalidUrl)
    {
        // Arrange
        var model = new SsoConfigurationDataRequest
        {
            ConfigType = SsoType.Saml2,
            IdpEntityId = "https://idp.example.com",
            IdpSingleSignOnServiceUrl = invalidUrl,
            IdpSingleLogoutServiceUrl = invalidUrl
        };

        // Act
        var results = model.Validate(_validationContext).ToList();

        // Assert
        Assert.Contains(results, r => r.ErrorMessage == "IdpSingleSignOnServiceUrlInvalid");
        Assert.Contains(results, r => r.ErrorMessage == "IdpSingleLogoutServiceUrlInvalid");
    }

    [Fact]
    public void Validate_Saml2_MissingSignOnUrl_AlwaysReturnsError()
    {
        // Arrange - SignOnUrl is always required for SAML2, regardless of EntityId format
        var model = new SsoConfigurationDataRequest
        {
            ConfigType = SsoType.Saml2,
            IdpEntityId = "https://idp.example.com", // Valid URI
            IdpSingleSignOnServiceUrl = "" // Missing - always causes error
        };

        // Act
        var results = model.Validate(_validationContext).ToList();

        // Assert - Should always fail validation when SignOnUrl is missing
        Assert.Contains(results, r => r.ErrorMessage == "IdpSingleSignOnServiceUrlValidationError");
    }

    [Fact]
    public void Validate_Saml2_InvalidCertificate_ReturnsError()
    {
        // Arrange
        var model = new SsoConfigurationDataRequest
        {
            ConfigType = SsoType.Saml2,
            IdpEntityId = "https://idp.example.com",
            IdpSingleSignOnServiceUrl = "https://sso.example.com",
            IdpX509PublicCert = "invalid-certificate-data"
        };

        // Act
        var results = model.Validate(_validationContext).ToList();

        // Assert
        Assert.Contains(results, r => r.ErrorMessage.Contains("IdpX509PublicCert") && r.ErrorMessage.Contains("ValidationError"));
    }

    // TODO: On server, make public certificate required for SAML2 SSO: https://bitwarden.atlassian.net/browse/PM-26028
    [Fact]
    public void Validate_Saml2_EmptyCertificate_PassesValidation()
    {
        // Arrange
        var model = new SsoConfigurationDataRequest
        {
            ConfigType = SsoType.Saml2,
            IdpEntityId = "https://idp.example.com",
            IdpSingleSignOnServiceUrl = "https://sso.example.com",
            IdpX509PublicCert = ""
        };

        // Act
        var results = model.Validate(_validationContext).ToList();

        // Assert
        Assert.DoesNotContain(results, r => r.MemberNames.Contains("IdpX509PublicCert"));
    }

    /// <summary>
    /// The Admin Console offers SHA-256, SHA-384, and SHA-512. A save also accepts an empty value, SHA-1, and the
    /// URIs that older web clients saved, so every config that organizations hold today still saves. The comparison
    /// ignores case.
    /// </summary>
    [Theory]
    [MemberData(nameof(AcceptedSamlSigningAlgorithmCases))]
    public void Validate_SamlSigningAlgorithmSupportedOrEmpty_ReturnsNoErrors(
        SsoType configType, string field, string? value)
    {
        // Arrange
        var model = CreateValidModel(configType);
        SetSamlSigningAlgorithm(model, field, value);

        // Act
        var results = model.Validate(_validationContext).ToList();

        // Assert
        Assert.Empty(results);
    }

    /// <summary>
    /// A save rejects any other value in a SAML signing algorithm field, for every config type, because the save
    /// stores these fields for every config type. The error names the field, so the admin knows which field to fix.
    /// </summary>
    [Theory]
    [MemberData(nameof(UnsupportedSamlSigningAlgorithmCases))]
    public void Validate_SamlSigningAlgorithmOtherValue_ReturnsAnErrorForTheField(
        SsoType configType, string field, string value)
    {
        // Arrange
        var model = CreateValidModel(configType);
        SetSamlSigningAlgorithm(model, field, value);

        // Act
        var results = model.Validate(_validationContext).ToList();

        // Assert
        var result = Assert.Single(results);
        Assert.Equal(SamlSigningAlgorithmValidationError, result.ErrorMessage);
        Assert.Equal([field], result.MemberNames);
    }

    /// <summary>
    /// Each SAML signing algorithm field gets its own error, so the admin sees every field to fix after one save.
    /// </summary>
    [Theory]
    [InlineData(SsoType.OpenIdConnect)]
    [InlineData(SsoType.Saml2)]
    public void Validate_AllSamlSigningAlgorithmsUnsupported_ReturnsAnErrorForEachField(SsoType configType)
    {
        // Arrange
        var model = CreateValidModel(configType);
        foreach (var field in _samlSigningAlgorithmFields)
        {
            SetSamlSigningAlgorithm(model, field, NotAnAlgorithm);
        }

        // Act
        var results = model.Validate(_validationContext).ToList();

        // Assert
        Assert.All(results, r => Assert.Equal(SamlSigningAlgorithmValidationError, r.ErrorMessage));
        Assert.Equal(_samlSigningAlgorithmFields, results.Select(r => Assert.Single(r.MemberNames)));
    }

    /// <summary>
    /// A save stores each supported algorithm as the URI that SSO login uses. A URI that older web clients saved
    /// becomes the URI of the same algorithm, and a URI in another case becomes the defined case, because SSO login
    /// does not accept every form of the URI.
    /// </summary>
    [Theory]
    [MemberData(nameof(StoredSamlSigningAlgorithmCases))]
    public void ToConfigurationData_SamlSigningAlgorithm_StoresTheUriAsDefined(
        string field, string value, string expected)
    {
        // Arrange
        var model = CreateValidModel(SsoType.Saml2);
        SetSamlSigningAlgorithm(model, field, value);

        // Act
        var result = model.ToConfigurationData();

        // Assert
        Assert.Equal(expected, GetSamlSigningAlgorithm(result, field));
    }

    /// <summary>
    /// Without a value, the service provider outbound signing algorithm gets the default, and the other fields stay
    /// empty, so SSO login uses its own defaults for them.
    /// </summary>
    [Theory]
    [InlineData(nameof(SsoConfigurationDataRequest.SpOutboundSigningAlgorithm), SamlSigningAlgorithms.Default)]
    [InlineData(nameof(SsoConfigurationDataRequest.SpMinIncomingSigningAlgorithm), null)]
    [InlineData(nameof(SsoConfigurationDataRequest.IdpOutboundSigningAlgorithm), null)]
    public void ToConfigurationData_SamlSigningAlgorithmNull_StoresTheDefaultOrNull(string field, string? expected)
    {
        // Arrange
        var model = CreateValidModel(SsoType.Saml2);
        SetSamlSigningAlgorithm(model, field, null);

        // Act
        var result = model.ToConfigurationData();

        // Assert
        Assert.Equal(expected, GetSamlSigningAlgorithm(result, field));
    }

    private static SsoConfigurationDataRequest CreateValidModel(SsoType configType) => configType switch
    {
        SsoType.OpenIdConnect => new SsoConfigurationDataRequest
        {
            ConfigType = SsoType.OpenIdConnect,
            Authority = "https://example.com",
            ClientId = "test-client",
            ClientSecret = "test-secret",
        },
        SsoType.Saml2 => new SsoConfigurationDataRequest
        {
            ConfigType = SsoType.Saml2,
            IdpEntityId = "https://idp.example.com",
            IdpSingleSignOnServiceUrl = "https://sso.example.com",
        },
        _ => throw new ArgumentOutOfRangeException(nameof(configType)),
    };

    private static void SetSamlSigningAlgorithm(SsoConfigurationDataRequest model, string field, string? value)
    {
        switch (field)
        {
            case nameof(SsoConfigurationDataRequest.SpOutboundSigningAlgorithm):
                model.SpOutboundSigningAlgorithm = value;
                break;
            case nameof(SsoConfigurationDataRequest.SpMinIncomingSigningAlgorithm):
                model.SpMinIncomingSigningAlgorithm = value;
                break;
            case nameof(SsoConfigurationDataRequest.IdpOutboundSigningAlgorithm):
                model.IdpOutboundSigningAlgorithm = value;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(field));
        }
    }

    private static string? GetSamlSigningAlgorithm(SsoConfigurationData data, string field) => field switch
    {
        nameof(SsoConfigurationDataRequest.SpOutboundSigningAlgorithm) => data.SpOutboundSigningAlgorithm,
        nameof(SsoConfigurationDataRequest.SpMinIncomingSigningAlgorithm) => data.SpMinIncomingSigningAlgorithm,
        nameof(SsoConfigurationDataRequest.IdpOutboundSigningAlgorithm) => data.IdpOutboundSigningAlgorithm,
        _ => throw new ArgumentOutOfRangeException(nameof(field)),
    };

    private class TestI18nService : I18nService
    {
        public TestI18nService() : base(CreateMockLocalizerFactory()) { }

        private static IStringLocalizerFactory CreateMockLocalizerFactory()
        {
            var factory = Substitute.For<IStringLocalizerFactory>();
            var localizer = Substitute.For<IStringLocalizer>();

            localizer[Arg.Any<string>()].Returns(callInfo => new LocalizedString(callInfo.Arg<string>(), callInfo.Arg<string>()));
            localizer[Arg.Any<string>(), Arg.Any<object[]>()].Returns(callInfo => new LocalizedString(callInfo.Arg<string>(), callInfo.Arg<string>()));

            factory.Create(Arg.Any<string>(), Arg.Any<string>()).Returns(localizer);
            return factory;
        }
    }
}
