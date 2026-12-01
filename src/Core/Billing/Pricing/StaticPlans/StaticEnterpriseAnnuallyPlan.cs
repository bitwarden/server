using Bit.Core.Billing.Enums;
using Bit.Core.Models.StaticStore;

namespace Bit.Core.Billing.Pricing.StaticPlans;

/// <summary>
/// The FedRAMP catalog's copy of the cloud Enterprise (Annually) plan, with every price set to zero and every
/// Stripe price ID removed.
/// </summary>
public sealed record StaticEnterpriseAnnuallyPlan : Plan
{
    public StaticEnterpriseAnnuallyPlan()
    {
        Type = PlanType.EnterpriseAnnually;
        ProductTier = ProductTierType.Enterprise;
        Name = "Enterprise (Annually)";
        IsAnnual = true;
        NameLocalizationKey = "planNameEnterprise";
        DescriptionLocalizationKey = "planDescEnterprise";
        TrialPeriodDays = 7;

        HasSelfHost = true;
        HasPolicies = true;
        HasGroups = true;
        HasDirectory = true;
        HasEvents = true;
        HasTotp = true;
        Has2fa = true;
        HasApi = true;
        HasSso = true;
        HasOrganizationDomains = true;
        HasKeyConnector = true;
        HasScim = true;
        HasResetPassword = true;
        UsersGetPremium = true;
        HasCustomPermissions = true;
        HasMyItems = true;
        HasInviteLinks = true;
        HasRiskInsights = true;

        UpgradeSortOrder = 4;
        DisplaySortOrder = 4;
        LegacyYear = null;
        Disabled = false;

        PasswordManager = new PasswordManagerPlanFeatures
        {
            BaseSeats = 0,
            MaxSeats = null,
            AllowSeatAutoscale = true,
            HasAdditionalSeatsOption = true,
            BaseStorageGb = 5,
            HasAdditionalStorageOption = true,
            MaxCollections = null
        };

        SecretsManager = new SecretsManagerPlanFeatures
        {
            BaseSeats = 0,
            MaxSeats = null,
            HasAdditionalSeatsOption = true,
            AllowSeatAutoscale = true,
            BaseServiceAccount = 50,
            MaxServiceAccounts = null,
            AllowServiceAccountsAutoscale = true,
            HasAdditionalServiceAccountOption = true,
            AdditionalPricePerServiceAccount = 0,
            MaxProjects = 0
        };

        PrivilegedControls = new PrivilegedControlsPlanFeatures
        {
            BaseSeats = 0
        };
    }
}
