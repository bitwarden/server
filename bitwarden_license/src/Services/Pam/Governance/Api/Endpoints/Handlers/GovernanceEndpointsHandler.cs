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
    IGetGovernanceSummaryQuery summaryQuery,
    IListGovernanceCoverageQuery coverageQuery,
    IListGatingGapsQuery gatingGapsQuery,
    IGetGovernanceActivityQuery activityQuery,
    IListGovernanceRuleChangesQuery ruleChangesQuery)
{
    public async Task<GovernanceSummaryResponseModel> GetSummary(Guid orgId, GovernanceRangeRequestModel range)
    {
        var (start, end) = range.ToRange();
        return new GovernanceSummaryResponseModel(await summaryQuery.GetAsync(orgId, start, end));
    }

    public async Task<GovernanceCoverageListResponseModel> GetCollectionCoverage(
        Guid orgId, GovernanceCoverageRequestModel request)
    {
        var (start, end) = request.ToRange();
        var result = await coverageQuery.ListAsync(
            orgId, start, end, request.UngovernedOnly ?? false, request.Offset, request.EffectivePageSize);

        return new GovernanceCoverageListResponseModel(
            result.Page.Items.Select(c => new GovernanceCollectionCoverageResponseModel(c)),
            result.Page.TotalCount,
            GovernancePaging.Encode(result.Page.NextOffset),
            result.CredentialAccessIncluded);
    }

    public async Task<GovernanceListResponseModel<GovernanceGatingGapResponseModel>> GetGatingGaps(
        Guid orgId, GovernancePageRequestModel request)
    {
        var page = await gatingGapsQuery.ListAsync(orgId, request.Offset, request.EffectivePageSize);

        return new GovernanceListResponseModel<GovernanceGatingGapResponseModel>(
            page.Items.Select(g => new GovernanceGatingGapResponseModel(g)),
            page.TotalCount,
            GovernancePaging.Encode(page.NextOffset));
    }

    public async Task<GovernanceActivityResponseModel> GetActivity(Guid orgId, GovernanceActivityRequestModel request)
    {
        var (start, end) = request.ToRange();
        return new GovernanceActivityResponseModel(await activityQuery.GetAsync(orgId, start, end));
    }

    public async Task<GovernanceRuleChangeListResponseModel> GetRuleChanges(
        Guid orgId, GovernanceRuleChangesRequestModel request)
    {
        var (start, end) = request.ToRange();
        var result = await ruleChangesQuery.ListAsync(orgId, start, end, request.Offset, request.EffectivePageSize);

        return new GovernanceRuleChangeListResponseModel(
            result.Page.Items.Select(c => new GovernanceRuleChangeResponseModel(c)),
            result.Page.TotalCount,
            GovernancePaging.Encode(result.Page.NextOffset),
            result.Truncated);
    }
}
