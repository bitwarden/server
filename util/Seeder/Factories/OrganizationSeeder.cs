using Bit.Core.AdminConsole.Entities;
using Bit.Core.Billing.Enums;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Utilities;
using Bit.Seeder.Models;
using Bit.Seeder.Services;
using Provider = Bit.Core.AdminConsole.Entities.Provider.Provider;

namespace Bit.Seeder.Factories;

internal static class OrganizationSeeder
{
    internal static Organization Create(OrganizationSeed seed, IManglerService manglerService)
    {
        var org = new Organization
        {
            Id = CombGuid.Generate(),
            Identifier = manglerService.Mangle(seed.Domain),
            Name = manglerService.Mangle(seed.Name),
            BillingEmail = BillingEmailSeeder.DeriveBillingEmail(seed.Domain),
            Seats = seed.Seats,
            Status = OrganizationStatusType.Created,
            PublicKey = seed.PublicKey,
            PrivateKey = seed.PrivateKey,
            // A fresh Organization has null gateway fields and PlanFeatures never touches them,
            // so direct assignment matches the former "only set non-null values" mutator.
            Gateway = seed.Gateway,
            GatewayCustomerId = seed.GatewayCustomerId,
            GatewaySubscriptionId = seed.GatewaySubscriptionId
        };

        // Order matters: plan defaults first, then overrides layered on top, then Secrets Manager,
        // which reads the PlanType and Seats the earlier steps established.
        PlanFeatures.Apply(org, seed.PlanType);
        PlanFeatures.ApplyOrganizationOverrides(org, seed.Overrides);

        if (seed.EnableSecretsManager)
        {
            PlanFeatures.EnableSecretsManager(org, seed.SmSeats, seed.SmServiceAccounts);
        }

        return org;
    }
}

internal static class OrganizationExtensions
{
    /// <summary>
    /// Creates an OrganizationUser in the requested status through the matching <see cref="OrganizationUser"/>
    /// factory method. The encryptedOrgKey should be generated using sdkService.GenerateUserOrganizationKey()
    /// and is required for Confirmed and Revoked members.
    /// Invited and Staged members are recorded by <see cref="OrganizationUser.Email"/>, with no <c>UserId</c> or
    /// <c>Key</c>, and a Staged member's <c>ExternalId</c> is the user's ID. A Revoked member is a Confirmed
    /// member revoked with <see cref="RevocationReason.Manual"/>.
    /// </summary>
    internal static OrganizationUser CreateOrganizationUserWithKey(
        this Organization organization,
        User user,
        OrganizationUserType type,
        OrganizationUserStatusType status,
        string? encryptedOrgKey)
    {
        var organizationUser = status switch
        {
            OrganizationUserStatusType.Invited =>
                OrganizationUser.CreateInvited(organization.Id, user.Email, type),
            OrganizationUserStatusType.Staged =>
                OrganizationUser.CreateStaged(organization.Id, user.Email, user.Id.ToString(), type),
            OrganizationUserStatusType.Accepted =>
                OrganizationUser.CreateAccepted(organization.Id, user.Id, type),
            OrganizationUserStatusType.Confirmed =>
                CreateConfirmed(organization, user, type, encryptedOrgKey),
            OrganizationUserStatusType.Revoked =>
                CreateRevoked(organization, user, type, encryptedOrgKey),
            _ => throw new ArgumentOutOfRangeException(nameof(status), status, null)
        };

        organizationUser.AccessPam = organization.UsePam;
        organizationUser.AccessSecretsManager = organization.SmSeats.HasValue;
        return organizationUser;
    }

    /// <summary>
    /// Converts the organization into a client managed by the provider on <paramref name="managedPlanType"/>, with the
    /// same entity changes as <c>ProviderBillingService.AddExistingOrganization</c>.
    /// </summary>
    internal static void ConvertToManagedClient(
        this Organization organization, Provider provider, PlanType managedPlanType)
    {
        var plan = new Organization();
        PlanFeatures.Apply(plan, managedPlanType);

        organization.Plan = plan.Plan;
        organization.PlanType = plan.PlanType;
        organization.MaxCollections = plan.MaxCollections;
        organization.MaxStorageGb = plan.MaxStorageGb;
        organization.UsePolicies = plan.UsePolicies;
        organization.UseMyItems = plan.UseMyItems;
        organization.UseSso = plan.UseSso;
        organization.UseOrganizationDomains = plan.UseOrganizationDomains;
        organization.UseGroups = plan.UseGroups;
        organization.UseEvents = plan.UseEvents;
        organization.UseDirectory = plan.UseDirectory;
        organization.UseTotp = plan.UseTotp;
        organization.Use2fa = plan.Use2fa;
        organization.UseApi = plan.UseApi;
        organization.UseResetPassword = plan.UseResetPassword;
        organization.SelfHost = plan.SelfHost;
        organization.UsersGetPremium = plan.UsersGetPremium;
        organization.UseCustomPermissions = plan.UseCustomPermissions;
        organization.UseScim = plan.UseScim;
        organization.UseRiskInsights = plan.UseRiskInsights;
        organization.UseKeyConnector = plan.UseKeyConnector;

        organization.BillingEmail = provider.BillingEmail!;
        organization.GatewaySubscriptionId = null;
        organization.ExpirationDate = null;
        organization.MaxAutoscaleSeats = null;
        organization.Status = OrganizationStatusType.Managed;
    }

    private static OrganizationUser CreateConfirmed(
        Organization organization, User user, OrganizationUserType type, string? encryptedOrgKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(encryptedOrgKey);
        return OrganizationUser.CreateConfirmed(organization.Id, user.Id, encryptedOrgKey, type);
    }

    private static OrganizationUser CreateRevoked(
        Organization organization, User user, OrganizationUserType type, string? encryptedOrgKey)
    {
        var organizationUser = CreateConfirmed(organization, user, type, encryptedOrgKey);
        organizationUser.Revoke(RevocationReason.Manual);
        return organizationUser;
    }
}
