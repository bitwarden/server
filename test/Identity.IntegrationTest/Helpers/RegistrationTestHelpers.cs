using System.Text.Json.Nodes;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Auth.Models.Business.Tokenables;
using Bit.Core.Entities;
using Bit.Core.KeyManagement.Models.Api.Request;
using Bit.Core.Repositories;
using Bit.IntegrationTestCommon.Factories;
using Bit.Test.Common.Constants;
using Bit.Test.Common.Helpers;
using Microsoft.AspNetCore.DataProtection;

namespace Bit.Identity.IntegrationTest.Helpers;

/// <summary>
/// Arrange helpers for the registration tests: organizations with invite links, registration tokens, and V2 account
/// keys.
/// </summary>
public static class RegistrationTestHelpers
{
    public const string V2WrappedPrivateKey = "7.AOs41Hd8OQiCPXjyJKCiDA==";
    public const string V2WrappedSigningKey = "7.DRv74Kg1RSlFSam1MNFlGD==";
    public const string V2SignedPublicKey = "signed-public-key";
    public const string V2SecurityState = "v2";
    public const int V2SecurityVersion = 2;

    public static AccountKeysRequestModel BuildV2AccountKeys() => new()
    {
        AccountPublicKey = TestEncryptionConstants.PublicKey,
        UserKeyEncryptedAccountPrivateKey = V2WrappedPrivateKey,
        PublicKeyEncryptionKeyPair = new PublicKeyEncryptionKeyPairRequestModel
        {
            PublicKey = TestEncryptionConstants.PublicKey,
            WrappedPrivateKey = V2WrappedPrivateKey,
            SignedPublicKey = V2SignedPublicKey,
        },
        SignatureKeyPair = new SignatureKeyPairRequestModel
        {
            SignatureAlgorithm = "ed25519",
            WrappedSigningKey = V2WrappedSigningKey,
            VerifyingKey = TestEncryptionConstants.V2VerifyingKey,
        },
        SecurityState = new SecurityStateModel
        {
            SecurityState = V2SecurityState,
            SecurityVersion = V2SecurityVersion,
        },
    };

    public static async Task<(Organization Org, OrganizationInviteLink InviteLink)> SeedOrgWithClaimedDomainAndInviteLinkAsync(
        IdentityApplicationFactory factory, string claimedDomain, IEnumerable<string>? allowedDomains = null)
    {
        var organizationRepository = factory.Services.GetRequiredService<IOrganizationRepository>();
        var organizationDomainRepository = factory.Services.GetRequiredService<IOrganizationDomainRepository>();
        var policyRepository = factory.Services.GetRequiredService<IPolicyRepository>();
        var organizationInviteLinkRepository = factory.Services.GetRequiredService<IOrganizationInviteLinkRepository>();

        var organization = new Organization
        {
            Name = $"ClaimedDomainOrg-{Guid.NewGuid():N}",
            BillingEmail = $"billing+{Guid.NewGuid():N}@example.com",
            Plan = "Enterprise",
            Enabled = true,
            UsePolicies = true,
            UseOrganizationDomains = true,
            UseInviteLinks = true,
        };
        organization = await organizationRepository.CreateAsync(organization);

        var domain = new OrganizationDomain
        {
            OrganizationId = organization.Id,
            DomainName = claimedDomain,
            Txt = "bw-test",
        };
        domain.SetVerifiedDate();
        await organizationDomainRepository.CreateAsync(domain);

        var policy = new Policy
        {
            OrganizationId = organization.Id,
            Type = PolicyType.BlockClaimedDomainAccountCreation,
            Enabled = true,
        };
        await policyRepository.CreateAsync(policy);

        var inviteLink = new OrganizationInviteLink
        {
            OrganizationId = organization.Id,
            Invite = "opaque-invite-blob",
            SupportsConfirmation = false,
        };
        inviteLink.SetAllowedDomains(allowedDomains ?? new[] { claimedDomain });
        inviteLink.SetNewId();
        inviteLink.SetNewCode();
        await organizationInviteLinkRepository.CreateAsync(inviteLink);

        return (organization, inviteLink);
    }

    public static async Task<(Organization Org, OrganizationInviteLink InviteLink)> SeedOrgWithInviteLinkAsync(
        IdentityApplicationFactory factory, IEnumerable<string>? allowedDomains = null)
    {
        var organizationRepository = factory.Services.GetRequiredService<IOrganizationRepository>();
        var organizationInviteLinkRepository = factory.Services.GetRequiredService<IOrganizationInviteLinkRepository>();

        var organization = new Organization
        {
            Name = $"OtherOrg-{Guid.NewGuid():N}",
            BillingEmail = $"billing+{Guid.NewGuid():N}@example.com",
            Plan = "Enterprise",
            Enabled = true,
            UsePolicies = true,
            UseInviteLinks = true,
        };
        organization = await organizationRepository.CreateAsync(organization);

        var inviteLink = new OrganizationInviteLink
        {
            OrganizationId = organization.Id,
            Invite = "opaque-invite-blob",
            SupportsConfirmation = false,
        };
        inviteLink.SetAllowedDomains(allowedDomains ?? Array.Empty<string>());
        inviteLink.SetNewId();
        inviteLink.SetNewCode();
        await organizationInviteLinkRepository.CreateAsync(inviteLink);

        return (organization, inviteLink);
    }

    // TODO: PM-45479 - Delete this helper with the TokenWithoutEmailSent tests.
    /// <summary>
    /// Mints a registration token whose payload has no EmailSent field, the shape of tokens issued before
    /// that property existed. Protected with the same purpose and prefix the real token factory uses.
    /// </summary>
    public static string ProtectRegistrationTokenWithoutEmailSent(IdentityApplicationFactory factory, string email, string name)
    {
        var payload = JsonNode.Parse(RegistrationEmailVerificationTokenTestHelper.Create(email, name).ToToken().ToString())!.AsObject();
        payload.Remove(nameof(RegistrationEmailVerificationTokenable.EmailSent));

        var protector = factory.GetService<IDataProtectionProvider>()
            .CreateProtector(RegistrationEmailVerificationTokenable.DataProtectorPurpose);
        return RegistrationEmailVerificationTokenable.ClearTextPrefix + protector.Protect(payload.ToJsonString());
    }
}
