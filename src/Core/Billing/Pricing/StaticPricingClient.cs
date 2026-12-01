using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Pricing.StaticPlans;
using Bit.Core.Exceptions;

namespace Bit.Core.Billing.Pricing;

using OrganizationPlan = Bit.Core.Models.StaticStore.Plan;
using PremiumPlan = Premium.Plan;

/// <summary>
/// Serves the compiled-in FedRAMP plan catalog when the deployment has no payment processor.
/// </summary>
public sealed class StaticPricingClient : IPricingClient
{
    private static readonly OrganizationPlan _enterpriseAnnually = new StaticEnterpriseAnnuallyPlan();
    private static readonly PremiumPlan _premium = new StaticPremiumPlan();

    public Task<OrganizationPlan?> GetPlan(PlanType planType) =>
        Task.FromResult(planType == PlanType.EnterpriseAnnually ? _enterpriseAnnually : null);

    public async Task<OrganizationPlan> GetPlanOrThrow(PlanType planType) =>
        await GetPlan(planType) ?? throw new NotFoundException($"Could not find plan for type {planType}");

    public Task<List<OrganizationPlan>> ListPlans() =>
        Task.FromResult(new List<OrganizationPlan> { _enterpriseAnnually });

    public Task<PremiumPlan> GetAvailablePremiumPlan() => Task.FromResult(_premium);

    public Task<List<PremiumPlan>> ListPremiumPlans() =>
        Task.FromResult(new List<PremiumPlan> { _premium });
}
