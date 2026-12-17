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
/// so the email address comes from the mail attribute. The
/// <see cref="FeatureFlagKeys.PM43656_DisableExactUriClaimTypeMatching"/> feature flag restores letters-only
/// matching for URI claim types. Each test that turns on the feature flag says so in its summary. Remove those
/// tests with the feature flag.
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
            .BuildAsync();

        // Act and Assert
        await AssertExternalCallbackUsesMailAttributeAsync(testData, mailAttributeEmail, otherAttributeEmail,
            Saml2ClaimTypes.UserId);
    }

    /// <summary>
    /// The Keycloak built-in "X500 email" SAML mapper sends the email address only in the PKCS #9 emailAddress
    /// attribute. The provider user ID contains no "@", so the controller reads the email address from that
    /// attribute. Without this match, users of that mapper cannot sign in with SSO.
    /// </summary>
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

    /// <summary>
    /// The email claim type differs from the WS-* email claim type only in punctuation. A URI claim type matches
    /// only the same URI, so the controller finds no email address and creates no user.
    /// </summary>
    [Fact]
    public async Task ExternalCallback_UriEmailClaimTypeWithDifferentPunctuation_CreatesNoUser()
    {
        // Arrange
        var email = $"mail_{Guid.NewGuid()}@test.com";
        var testData = await BuildUriEmailClaimTypeWithDifferentPunctuationTestData(email).BuildAsync();

        // Act
        await testData.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false })
            .GetAsync("/Account/ExternalCallback");

        // Assert
        var userRepository = testData.Factory.Services.GetRequiredService<IUserRepository>();
        Assert.Null(await userRepository.GetByEmailAsync(email));
    }

    /// <summary>
    /// This test turns on the <see cref="FeatureFlagKeys.PM43656_DisableExactUriClaimTypeMatching"/> feature flag.
    /// Remove it with the feature flag. The email claim type differs from the WS-* email claim type only in
    /// punctuation. The feature flag restores letters-only matching, so the controller finds the email address and
    /// creates the user, as it did before exact URI matching.
    /// </summary>
    [Fact]
    public async Task ExternalCallback_UriEmailClaimTypeWithDifferentPunctuationAndFeatureFlagOn_CreatesUser()
    {
        // Arrange
        var email = $"mail_{Guid.NewGuid()}@test.com";
        var testData = await BuildUriEmailClaimTypeWithDifferentPunctuationTestData(email)
            .WithPM43656DisableExactUriClaimTypeMatchingFlag()
            .BuildAsync();

        // Act
        await testData.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false })
            .GetAsync("/Account/ExternalCallback");

        // Assert
        var userRepository = testData.Factory.Services.GetRequiredService<IUserRepository>();
        Assert.NotNull(await userRepository.GetByEmailAsync(email));
    }

    /// <summary>
    /// An existing account has an SSO link, and the identity provider then changes the provider user ID. The
    /// identity provider sends the account email in the uid OID attribute, before a different address in the mail
    /// attribute. Exact URI matching reads the mail attribute, so the controller finds no account for that address
    /// and creates a second account. This test records the current behavior. It does not show the behavior that we
    /// want.
    /// </summary>
    [Fact]
    public async Task ExternalCallback_ProviderUserIdChangedAndUidHoldsAccountEmail_CreatesSecondAccount()
    {
        // Arrange
        var staleExternalId = $"stale_{Guid.NewGuid()}";
        var mailAttributeEmail = $"mail_{Guid.NewGuid()}@test.com";
        var testData = await BuildChangedProviderUserIdTestData(staleExternalId, mailAttributeEmail).BuildAsync();
        Debug.Assert(testData.Organization is not null && testData.User is not null);

        // Act
        await testData.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false })
            .GetAsync("/Account/ExternalCallback");

        // Assert - The controller created a second account for the mail attribute address and linked it to SSO.
        var userRepository = testData.Factory.Services.GetRequiredService<IUserRepository>();
        var secondAccount = await userRepository.GetByEmailAsync(mailAttributeEmail);
        Assert.NotNull(secondAccount);
        Assert.NotEqual(testData.User.Id, secondAccount.Id);

        var ssoUserRepository = testData.Factory.Services.GetRequiredService<ISsoUserRepository>();
        Assert.NotNull(
            await ssoUserRepository.GetByUserIdOrganizationIdAsync(testData.Organization.Id, secondAccount.Id));

        // Assert - The existing account keeps its stale SSO link and its organization membership.
        var existingAccountSsoUser =
            await ssoUserRepository.GetByUserIdOrganizationIdAsync(testData.Organization.Id, testData.User.Id);
        Assert.NotNull(existingAccountSsoUser);
        Assert.Equal(staleExternalId, existingAccountSsoUser.ExternalId);

        var organizationUserRepository = testData.Factory.Services.GetRequiredService<IOrganizationUserRepository>();
        var organizationUsers = await organizationUserRepository.GetManyByOrganizationAsync(
            testData.Organization.Id, null);
        Assert.Contains(organizationUsers, ou => ou.UserId == testData.User.Id);
        Assert.Contains(organizationUsers, ou => ou.UserId == secondAccount.Id);
    }

    /// <summary>
    /// This test turns on the <see cref="FeatureFlagKeys.PM43656_DisableExactUriClaimTypeMatching"/> feature flag.
    /// Remove it with the feature flag. An existing account has an SSO link, and the identity provider then changes
    /// the provider user ID. The identity provider sends the account email in the uid OID attribute, before a
    /// different address in the mail attribute. Letters-only matching reads the uid attribute, so the controller
    /// finds the existing account by email and resets its SSO link. This test records the behavior before exact
    /// URI matching.
    /// </summary>
    [Fact]
    public async Task ExternalCallback_ProviderUserIdChangedAndUidHoldsAccountEmailAndFeatureFlagOn_ResetsSsoLinkOfExistingAccount()
    {
        // Arrange
        var staleExternalId = $"stale_{Guid.NewGuid()}";
        var mailAttributeEmail = $"mail_{Guid.NewGuid()}@test.com";
        var testData = await BuildChangedProviderUserIdTestData(staleExternalId, mailAttributeEmail)
            .WithPM43656DisableExactUriClaimTypeMatchingFlag()
            .BuildAsync();
        Debug.Assert(testData.Organization is not null && testData.User is not null);

        // Act
        await testData.Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false })
            .GetAsync("/Account/ExternalCallback");

        // Assert - The controller reset the SSO link of the existing account and created no second account.
        var userRepository = testData.Factory.Services.GetRequiredService<IUserRepository>();
        Assert.Null(await userRepository.GetByEmailAsync(mailAttributeEmail));

        var ssoUserRepository = testData.Factory.Services.GetRequiredService<ISsoUserRepository>();
        var existingAccountSsoUser =
            await ssoUserRepository.GetByUserIdOrganizationIdAsync(testData.Organization.Id, testData.User.Id);
        Assert.NotNull(existingAccountSsoUser);
        Assert.NotEqual(staleExternalId, existingAccountSsoUser.ExternalId);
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
    /// Seeds an existing account with a confirmed organization membership and an SSO link with
    /// <paramref name="staleExternalId"/>. The identity provider sends a different provider user ID. It sends the
    /// account email in the uid OID attribute, then <paramref name="mailAttributeEmail"/> in the mail attribute.
    /// </summary>
    private static SsoTestDataBuilder BuildChangedProviderUserIdTestData(string staleExternalId,
        string mailAttributeEmail)
    {
        return new SsoTestDataBuilder()
            .WithSsoConfig(ssoConfig => ssoConfig.SetData(new SsoConfigurationData
            {
                ConfigType = SsoType.Saml2,
            }))
            .WithUser()
            .WithOrganizationUser()
            .WithSsoUser(ssoUser => ssoUser.ExternalId = staleExternalId)
            // Document order: the uid attribute with the account email first, then the mail attribute.
            .WithExternalClaims(accountEmail =>
            [
                new Claim(Saml2ClaimTypes.UserId, accountEmail!),
                new Claim(Saml2ClaimTypes.Email, mailAttributeEmail),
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
