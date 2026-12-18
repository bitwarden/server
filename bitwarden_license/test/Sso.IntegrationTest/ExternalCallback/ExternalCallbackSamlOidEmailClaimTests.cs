using System.Diagnostics;
using System.Security.Claims;
using Bit.Core;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models.Data;
using Bit.Core.Auth.Repositories;
using Bit.Core.Repositories;
using Bit.Sso.IntegrationTest.Helpers;
using Bit.Sso.Utilities.Saml2;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Bit.Sso.IntegrationTest.ExternalCallback;

/// <summary>
/// <c>/Account/ExternalCallback</c> reads the user's email address from the SAML mail attribute,
/// <see cref="Saml2ClaimTypes.Email"/>. Sustainsys.Saml2 uses each attribute name as the claim type, and many
/// identity providers name attributes by OID. Some identity providers also send an email-shaped value in other
/// OID attributes, for example <c>uid</c> or a user principal name. When the
/// <see cref="FeatureFlagKeys.PM43656_EnableStrictClaimTypeMatching"/> feature flag is on, an OID claim type
/// matches only the same OID, so the email address comes from the mail attribute. When the feature flag is off,
/// every claim type matches by letters only. Each test that turns off the feature flag says so in its summary.
/// Remove those tests with the feature flag.
/// </summary>
public class ExternalCallbackSamlOidEmailClaimTests
{
    /// <summary>
    /// An OID that Bitwarden does not declare.
    /// </summary>
    private const string _undeclaredOid = "urn:oid:1.2.3.4.5.6.7.8.9";

    /// <summary>
    /// The assertion carries an email-shaped value in a different OID attribute before the mail attribute.
    /// The controller reads the email address from the mail attribute, because an OID claim type matches only the
    /// same OID. If the controller read the other attribute, it could create or link an account for the wrong
    /// address.
    /// </summary>
    [Theory]
    [InlineData(Saml2ClaimTypes.UserId)]
    [InlineData(Saml2ClaimTypes.Pkcs9Email)]
    [InlineData(_undeclaredOid)]
    public async Task ExternalCallback_OtherOidAttributeBeforeMailAttribute_UsesMailAttribute(
        string otherOidClaimType)
    {
        // Arrange
        var mailAttributeEmail = $"mail_{Guid.NewGuid()}@test.com";
        var otherAttributeEmail = $"other_{Guid.NewGuid()}@test.com";
        var testData = await new SsoTestDataBuilder()
            .WithSsoConfig(ssoConfig => ssoConfig.SetData(new SsoConfigurationData
            {
                ConfigType = SsoType.Saml2,
            }))
            // Document order: the other OID attribute first, then the mail attribute.
            .WithExternalClaims(_ =>
            [
                new Claim(otherOidClaimType, otherAttributeEmail),
                new Claim(Saml2ClaimTypes.Email, mailAttributeEmail),
            ])
            .WithPM43656EnableStrictClaimTypeMatchingFlag()
            .BuildAsync();

        // Act and Assert
        await AssertExternalCallbackUsesMailAttributeAsync(testData, mailAttributeEmail, otherAttributeEmail,
            otherOidClaimType);
    }

    /// <summary>
    /// The assertion carries the mail attribute before an email-shaped value in the uid attribute. The controller
    /// reads the email address from the mail attribute. The result does not depend on the document order of the
    /// attributes.
    /// </summary>
    [Fact]
    public async Task ExternalCallback_MailAttributeBeforeUidAttribute_UsesMailAttribute()
    {
        // Arrange
        var mailAttributeEmail = $"mail_{Guid.NewGuid()}@test.com";
        var otherAttributeEmail = $"other_{Guid.NewGuid()}@test.com";
        var testData = await new SsoTestDataBuilder()
            .WithSsoConfig(ssoConfig => ssoConfig.SetData(new SsoConfigurationData
            {
                ConfigType = SsoType.Saml2,
            }))
            // Document order: the mail attribute first, then the uid attribute.
            .WithExternalClaims(_ =>
            [
                new Claim(Saml2ClaimTypes.Email, mailAttributeEmail),
                new Claim(Saml2ClaimTypes.UserId, otherAttributeEmail),
            ])
            .WithPM43656EnableStrictClaimTypeMatchingFlag()
            .BuildAsync();

        // Act and Assert
        await AssertExternalCallbackUsesMailAttributeAsync(testData, mailAttributeEmail, otherAttributeEmail,
            Saml2ClaimTypes.UserId);
    }

    /// <summary>
    /// Some identity providers send the email address only in an alternative attribute. Two examples are the
    /// PKCS #9 emailAddress attribute (Keycloak with its "X500 email" SAML mapper) and the legacy MACE mail
    /// attribute (a Shibboleth identity provider that uses the SAML 1 attribute names). The provider user ID
    /// contains no "@", so the controller reads the email address from that attribute. Without this match, users
    /// of these identity providers cannot sign in with SSO.
    /// </summary>
    [Theory]
    [InlineData(Saml2ClaimTypes.Pkcs9Email)]
    [InlineData(Saml2ClaimTypes.MaceMail)]
    public async Task ExternalCallback_OnlyAlternativeMailAttribute_UsesAlternativeMailAttribute(
        string alternativeMailClaimType)
    {
        // Arrange
        var email = $"alternative_{Guid.NewGuid()}@test.com";
        var testData = await new SsoTestDataBuilder()
            .WithSsoConfig(ssoConfig => ssoConfig.SetData(new SsoConfigurationData
            {
                ConfigType = SsoType.Saml2,
            }))
            .WithExternalClaims(_ =>
            [
                new Claim(alternativeMailClaimType, email),
            ])
            .WithPM43656EnableStrictClaimTypeMatchingFlag()
            .BuildAsync();

        var client = testData.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });

        // Act
        await client.GetAsync("/Account/ExternalCallback");

        // Assert
        var userRepository = testData.Factory.Services.GetRequiredService<IUserRepository>();
        Assert.NotNull(await userRepository.GetByEmailAsync(email));
    }

    /// <summary>
    /// The email claim type differs from the WS-* email claim type only in punctuation. A URI claim type matches
    /// only the same URI, so the controller finds no email address and creates no user.
    /// </summary>
    [Fact]
    public async Task ExternalCallback_UriEmailClaimTypeWithDifferentPunctuation_CreatesNoUser()
    {
        // Arrange
        var email = $"mail_{Guid.NewGuid()}@test.com";
        var testData = await BuildUriEmailClaimTypeWithDifferentPunctuationTestData(email)
            .WithPM43656EnableStrictClaimTypeMatchingFlag()
            .BuildAsync();

        // Act
        await testData.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false })
            .GetAsync("/Account/ExternalCallback");

        // Assert
        var userRepository = testData.Factory.Services.GetRequiredService<IUserRepository>();
        Assert.Null(await userRepository.GetByEmailAsync(email));
    }

    /// <summary>
    /// This test turns off the <see cref="FeatureFlagKeys.PM43656_EnableStrictClaimTypeMatching"/> feature flag.
    /// Remove it with the feature flag. The email claim type differs from the WS-* email claim type only in
    /// punctuation. Letters-only matching applies, so the controller finds the email address and creates the user,
    /// as it did before strict matching.
    /// </summary>
    [Fact]
    public async Task ExternalCallback_UriEmailClaimTypeWithDifferentPunctuationAndFeatureFlagOff_CreatesUser()
    {
        // Arrange
        var email = $"mail_{Guid.NewGuid()}@test.com";
        var testData = await BuildUriEmailClaimTypeWithDifferentPunctuationTestData(email)
            .WithPM43656EnableStrictClaimTypeMatchingFlag(false)
            .BuildAsync();

        // Act
        await testData.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false })
            .GetAsync("/Account/ExternalCallback");

        // Assert
        var userRepository = testData.Factory.Services.GetRequiredService<IUserRepository>();
        Assert.NotNull(await userRepository.GetByEmailAsync(email));
    }

    /// <summary>
    /// Configures SAML SSO. The identity provider sends <paramref name="email"/> only in a claim type that differs
    /// from the WS-* email claim type only in punctuation.
    /// </summary>
    private static SsoTestDataBuilder BuildUriEmailClaimTypeWithDifferentPunctuationTestData(string email)
    {
        return new SsoTestDataBuilder()
            .WithSsoConfig(ssoConfig => ssoConfig.SetData(new SsoConfigurationData
            {
                ConfigType = SsoType.Saml2,
            }))
            .WithExternalClaims(_ =>
            [
                new Claim("http://schemas.xmlsoap.org/ws/2005/05/identity/claims/email-address", email),
            ]);
    }

    /// <summary>
    /// Calls <c>/Account/ExternalCallback</c>, then asserts that the controller created the account and the SSO link
    /// for the address in the mail attribute, and created no account for the address in the other attribute.
    /// </summary>
    private static async Task AssertExternalCallbackUsesMailAttributeAsync(SsoTestData testData,
        string mailAttributeEmail, string otherAttributeEmail, string otherClaimType)
    {
        Debug.Assert(testData.Organization is not null);
        var client = testData.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });

        await client.GetAsync("/Account/ExternalCallback");

        var userRepository = testData.Factory.Services.GetRequiredService<IUserRepository>();
        var otherAttributeUser = await userRepository.GetByEmailAsync(otherAttributeEmail);
        Assert.True(otherAttributeUser == null,
            $"ExternalCallback read the email address from the claim '{otherClaimType}' instead of the mail " +
            $"attribute '{Saml2ClaimTypes.Email}'.");

        var mailAttributeUser = await userRepository.GetByEmailAsync(mailAttributeEmail);
        Assert.True(mailAttributeUser != null,
            $"ExternalCallback did not use the mail attribute '{Saml2ClaimTypes.Email}'. No account exists " +
            $"for the address in the mail attribute.");

        var ssoUserRepository = testData.Factory.Services.GetRequiredService<ISsoUserRepository>();
        Assert.NotNull(
            await ssoUserRepository.GetByUserIdOrganizationIdAsync(testData.Organization.Id, mailAttributeUser.Id));
    }
}
