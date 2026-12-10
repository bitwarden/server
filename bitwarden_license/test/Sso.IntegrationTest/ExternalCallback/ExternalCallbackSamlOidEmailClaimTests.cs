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
/// OID attributes, for example <c>uid</c> or a user principal name. An OID claim type matches only the same OID,
/// so the email address comes from the mail attribute. The <see cref="FeatureFlagKeys.PM43656_DisableExactUriClaimTypeMatching"/> kill switch restores letters-only
/// matching for URI claim types.
/// </summary>
public class ExternalCallbackSamlOidEmailClaimTests
{
    /// <summary>
    /// An OID that Bitwarden does not declare.
    /// </summary>
    private const string _undeclaredOid = "urn:oid:1.2.3.4.5.6.7.8.9";

    /*
    * The assertion carries an email-shaped value in a different OID attribute before the mail attribute.
    * The controller must read the email from the mail attribute.
    */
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
            .BuildAsync();

        // Act and Assert
        await AssertExternalCallbackUsesMailAttributeAsync(testData, mailAttributeEmail, otherAttributeEmail,
            otherOidClaimType);
    }

    /*
    * The same attributes in the opposite document order. The mail attribute comes first.
    */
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
            .BuildAsync();

        // Act and Assert
        await AssertExternalCallbackUsesMailAttributeAsync(testData, mailAttributeEmail, otherAttributeEmail,
            Saml2ClaimTypes.UserId);
    }

    /*
    * The Keycloak built-in "X500 email" SAML mapper sends the email address only in the PKCS #9 emailAddress
    * attribute. The provider user ID contains no "@", so the controller must read the email from that attribute.
    */
    [Fact]
    public async Task ExternalCallback_OnlyPkcs9EmailAttribute_UsesPkcs9EmailAttribute()
    {
        // Arrange
        var email = $"pkcs9_{Guid.NewGuid()}@test.com";
        var testData = await new SsoTestDataBuilder()
            .WithSsoConfig(ssoConfig => ssoConfig.SetData(new SsoConfigurationData
            {
                ConfigType = SsoType.Saml2,
            }))
            .WithExternalClaims(_ =>
            [
                new Claim(Saml2ClaimTypes.Pkcs9Email, email),
            ])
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

    /*
    * The email claim type differs from the WS-* email claim type only in punctuation. With the kill switch off,
    * the URI does not match, so the controller finds no email and creates no user. With the kill switch on,
    * letters-only matching finds the email, and the controller creates the user.
    */
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExternalCallback_UriEmailClaimTypeWithDifferentPunctuation_MatchesOnlyWhenKillSwitchIsOn(
        bool disableExactUriClaimTypeMatching)
    {
        // Arrange
        var email = $"mail_{Guid.NewGuid()}@test.com";
        var testData = await new SsoTestDataBuilder()
            .WithSsoConfig(ssoConfig => ssoConfig.SetData(new SsoConfigurationData
            {
                ConfigType = SsoType.Saml2,
            }))
            .WithPM43656DisableExactUriClaimTypeMatchingFlag(disableExactUriClaimTypeMatching)
            .WithExternalClaims(_ =>
            [
                new Claim("http://schemas.xmlsoap.org/ws/2005/05/identity/claims/email-address", email),
            ])
            .BuildAsync();

        var client = testData.Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });

        // Act
        await client.GetAsync("/Account/ExternalCallback");

        // Assert
        var userRepository = testData.Factory.Services.GetRequiredService<IUserRepository>();
        var user = await userRepository.GetByEmailAsync(email);
        Assert.Equal(disableExactUriClaimTypeMatching, user != null);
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
