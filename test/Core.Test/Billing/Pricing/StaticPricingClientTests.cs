using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Pricing;
using Bit.Core.Exceptions;
using Xunit;

namespace Bit.Core.Test.Billing.Pricing;

public class StaticPricingClientTests
{
    private readonly StaticPricingClient _sut = new();

    [Fact]
    public async Task GetPlan_EnterpriseAnnually_ReturnsEnterpriseRecord()
    {
        var plan = await _sut.GetPlan(PlanType.EnterpriseAnnually);

        Assert.NotNull(plan);
        Assert.Equal(PlanType.EnterpriseAnnually, plan.Type);
        Assert.Equal(ProductTierType.Enterprise, plan.ProductTier);
        Assert.Equal("Enterprise (Annually)", plan.Name);
        Assert.True(plan.IsAnnual);
        Assert.Equal("planNameEnterprise", plan.NameLocalizationKey);
        Assert.Equal("planDescEnterprise", plan.DescriptionLocalizationKey);
        Assert.Equal(4, plan.UpgradeSortOrder);
        Assert.Equal(4, plan.DisplaySortOrder);
        Assert.Equal(7, plan.TrialPeriodDays);
        Assert.Null(plan.LegacyYear);
        Assert.False(plan.Disabled);
    }

    [Fact]
    public async Task GetPlan_EnterpriseAnnually_AllFeatureSwitchesOn()
    {
        var plan = await _sut.GetPlan(PlanType.EnterpriseAnnually);

        Assert.NotNull(plan);
        Assert.True(plan.HasSelfHost);
        Assert.True(plan.HasPolicies);
        Assert.True(plan.HasGroups);
        Assert.True(plan.HasDirectory);
        Assert.True(plan.HasEvents);
        Assert.True(plan.HasTotp);
        Assert.True(plan.Has2fa);
        Assert.True(plan.HasApi);
        Assert.True(plan.HasSso);
        Assert.True(plan.HasOrganizationDomains);
        Assert.True(plan.HasKeyConnector);
        Assert.True(plan.HasScim);
        Assert.True(plan.HasResetPassword);
        Assert.True(plan.UsersGetPremium);
        Assert.True(plan.HasCustomPermissions);
        Assert.True(plan.HasMyItems);
        Assert.True(plan.HasInviteLinks);
        Assert.True(plan.HasRiskInsights);
    }

    [Fact]
    public async Task GetPlan_EnterpriseAnnually_PasswordManagerLimits()
    {
        var plan = await _sut.GetPlan(PlanType.EnterpriseAnnually);

        Assert.NotNull(plan);
        var passwordManager = plan.PasswordManager;
        Assert.Equal(0, passwordManager.BaseSeats);
        Assert.Null(passwordManager.MaxSeats);
        Assert.True(passwordManager.AllowSeatAutoscale);
        Assert.True(passwordManager.HasAdditionalSeatsOption);
        Assert.Equal(5, passwordManager.BaseStorageGb);
        Assert.True(passwordManager.HasAdditionalStorageOption);
        Assert.Null(passwordManager.MaxCollections);
    }

    [Fact]
    public async Task GetPlan_EnterpriseAnnually_SecretsManagerLimits()
    {
        var plan = await _sut.GetPlan(PlanType.EnterpriseAnnually);

        Assert.NotNull(plan);
        Assert.True(plan.SupportsSecretsManager);
        var secretsManager = plan.SecretsManager;
        Assert.Equal(0, secretsManager.BaseSeats);
        Assert.Null(secretsManager.MaxSeats);
        Assert.True(secretsManager.HasAdditionalSeatsOption);
        Assert.True(secretsManager.AllowSeatAutoscale);
        Assert.Equal(50, secretsManager.BaseServiceAccount);
        Assert.Null(secretsManager.MaxServiceAccounts);
        Assert.True(secretsManager.AllowServiceAccountsAutoscale);
        Assert.True(secretsManager.HasAdditionalServiceAccountOption);
        Assert.Equal(0, secretsManager.MaxProjects);
    }

    [Fact]
    public async Task GetPlan_EnterpriseAnnually_SupportsPrivilegedControlsWithZeroSeats()
    {
        var plan = await _sut.GetPlan(PlanType.EnterpriseAnnually);

        Assert.NotNull(plan);
        Assert.True(plan.SupportsPrivilegedControls);
        Assert.Equal(0, plan.PrivilegedControls.BaseSeats);
    }

    [Fact]
    public async Task GetPlan_EnterpriseAnnually_HasNoPricesOrStripeIds()
    {
        var plan = await _sut.GetPlan(PlanType.EnterpriseAnnually);

        Assert.NotNull(plan);
        var passwordManager = plan.PasswordManager;
        Assert.Null(passwordManager.StripePlanId);
        Assert.Null(passwordManager.StripeSeatPlanId);
#pragma warning disable CS0618 // Obsolete, but must still carry no Stripe ID
        Assert.Null(passwordManager.StripeProviderPortalSeatPlanId);
#pragma warning restore CS0618
        Assert.Null(passwordManager.StripeStoragePlanId);
        Assert.Null(passwordManager.StripePremiumAccessPlanId);
        Assert.Equal(0, passwordManager.BasePrice);
        Assert.Equal(0, passwordManager.SeatPrice);
        Assert.Equal(0, passwordManager.ProviderPortalSeatPrice);
        Assert.Equal(0, passwordManager.AdditionalStoragePricePerGb);
        Assert.Equal(0, passwordManager.PremiumAccessOptionPrice);

        var secretsManager = plan.SecretsManager;
        Assert.Null(secretsManager.StripeSeatPlanId);
        Assert.Null(secretsManager.StripeServiceAccountPlanId);
        Assert.Equal(0, secretsManager.SeatPrice);
        Assert.Equal(0, secretsManager.BasePrice);
        Assert.Equal(0, secretsManager.AdditionalPricePerServiceAccount);

        var privilegedControls = plan.PrivilegedControls;
        Assert.Null(privilegedControls.StripeSeatPlanId);
        Assert.Equal(0, privilegedControls.SeatPrice);
    }

    [Theory]
    [InlineData(PlanType.EnterpriseMonthly)]
    [InlineData(PlanType.Free)]
    [InlineData(PlanType.TeamsAnnually)]
    public async Task GetPlan_PlanTypeNotInCatalog_ReturnsNull(PlanType planType)
    {
        var plan = await _sut.GetPlan(planType);

        Assert.Null(plan);
    }

    [Fact]
    public async Task GetPlanOrThrow_EnterpriseAnnually_ReturnsEnterpriseRecord()
    {
        var plan = await _sut.GetPlanOrThrow(PlanType.EnterpriseAnnually);

        Assert.Equal(PlanType.EnterpriseAnnually, plan.Type);
    }

    [Theory]
    [InlineData(PlanType.EnterpriseMonthly)]
    [InlineData(PlanType.Free)]
    [InlineData(PlanType.TeamsAnnually)]
    public async Task GetPlanOrThrow_PlanTypeNotInCatalog_ThrowsNotFoundException(PlanType planType)
    {
        await Assert.ThrowsAsync<NotFoundException>(() => _sut.GetPlanOrThrow(planType));
    }

    [Fact]
    public async Task GetPlanOrThrow_PlanTypeNotInCatalog_ExceptionNamesPlanType()
    {
        var exception = await Assert.ThrowsAsync<NotFoundException>(() => _sut.GetPlanOrThrow(PlanType.TeamsAnnually));

        Assert.Equal("Could not find plan for type TeamsAnnually", exception.Message);
    }

    [Fact]
    public async Task ListPlans_ReturnsOnlyEnterpriseAnnually()
    {
        var plans = await _sut.ListPlans();

        var plan = Assert.Single(plans);
        Assert.Equal(PlanType.EnterpriseAnnually, plan.Type);
    }

    [Fact]
    public async Task ListPlans_CallerClearsReturnedList_NextCallStillReturnsCatalog()
    {
        (await _sut.ListPlans()).Clear();

        Assert.Single(await _sut.ListPlans());
    }

    [Fact]
    public async Task GetAvailablePremiumPlan_ReturnsPremiumRecord()
    {
        var plan = await _sut.GetAvailablePremiumPlan();

        Assert.Equal("Premium", plan.Name);
        Assert.True(plan.Available);
        Assert.Null(plan.LegacyYear);
        Assert.Equal(1, plan.Seat.Provided);
        Assert.Equal(5, plan.Storage.Provided);
        Assert.Equal(0, plan.Seat.Price);
        Assert.Equal(0, plan.Storage.Price);
        Assert.Null(plan.Seat.StripePriceId);
        Assert.Null(plan.Storage.StripePriceId);
    }

    [Fact]
    public async Task ListPremiumPlans_ReturnsOnlyPremiumRecord()
    {
        var plans = await _sut.ListPremiumPlans();

        var plan = Assert.Single(plans);
        Assert.Equal("Premium", plan.Name);
    }

    [Fact]
    public async Task ListPremiumPlans_CallerClearsReturnedList_NextCallStillReturnsCatalog()
    {
        (await _sut.ListPremiumPlans()).Clear();

        Assert.Single(await _sut.ListPremiumPlans());
    }
}
