using Bit.Services.Pam.Governance.Api.Models.Request;
using Bit.Services.Pam.Governance.Api.Models.Response;
using Bit.Services.Pam.Governance.Models;
using Bit.Services.Pam.Governance.Queries.Interfaces;

namespace Bit.Services.Pam.Governance.Api.Endpoints.Handlers;

/// <summary>
/// Handler for the <c>organizations/{orgId}/pam/governance</c> resource. Authorization (see
/// <c>ViewGovernanceRequirement</c>), the feature flags and the organization's entitlement all run in the middleware,
/// so the handler only maps requests to queries and results to response models.
/// </summary>
public class GovernanceEndpointsHandler(
    IListGatingGapsQuery gatingGapsQuery)
{
    public async Task<GovernanceListResponseModel<GovernanceGatingGapResponseModel>> GetGatingGaps(
        Guid orgId, GovernancePageRequestModel request)
    {
        var page = await gatingGapsQuery.ListAsync(orgId, request.Offset, request.EffectivePageSize);

        return new GovernanceListResponseModel<GovernanceGatingGapResponseModel>(
            page.Items.Select(g => new GovernanceGatingGapResponseModel(g)),
            page.TotalCount,
            GovernancePaging.Encode(page.NextOffset));
    }
}
