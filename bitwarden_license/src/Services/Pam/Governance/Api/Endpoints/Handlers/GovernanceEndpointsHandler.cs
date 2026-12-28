using Bit.Services.Pam.Governance.Api.Models.Response;
using Bit.Services.Pam.Governance.Queries.Interfaces;

namespace Bit.Services.Pam.Governance.Api.Endpoints.Handlers;

/// <summary>
/// Handler for the <c>organizations/{orgId}/pam/governance</c> resource. Authorization (see
/// <c>ViewGovernanceRequirement</c>), the feature flags and the organization's entitlement all run in the middleware,
/// so the handler only maps queries to response models.
/// </summary>
public class GovernanceEndpointsHandler(IGetGovernanceSummaryQuery summaryQuery)
{
    public async Task<GovernanceSummaryResponseModel> GetSummary(Guid orgId) =>
        new(await summaryQuery.GetAsync(orgId));
}
