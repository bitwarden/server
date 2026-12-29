using Bit.HttpExtensions;
using Bit.Services.Pam.Governance.Api.Models.Response;
using Bit.Services.Pam.Governance.Queries.Interfaces;

namespace Bit.Services.Pam.Governance.Api.Endpoints.Handlers;

/// <summary>
/// Handler for the <c>organizations/{orgId}/governance-coverage</c> resource. Authorization (see
/// <c>ViewGovernanceRequirement</c>), the feature flags and the organization's entitlement all run in the middleware,
/// so the handler only maps queries to response models.
/// </summary>
public class GovernanceEndpointsHandler(
    IGetGovernanceSummaryQuery summaryQuery,
    IListGatingGapsQuery gatingGapsQuery)
{
    public async Task<GovernanceSummaryResponseModel> GetSummary(Guid orgId) =>
        new(await summaryQuery.GetAsync(orgId));

    public async Task<ListResponseModel<GovernanceGatingGapResponseModel>> GetGatingGaps(Guid orgId)
    {
        var gaps = await gatingGapsQuery.ListAsync(orgId);
        return new(gaps.Select(g => new GovernanceGatingGapResponseModel(g)));
    }
}
