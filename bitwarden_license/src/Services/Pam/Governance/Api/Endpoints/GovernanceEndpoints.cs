using Bit.OrganizationAuthorization;
using Bit.Services.Pam.Governance.Api.Authorization;
using Bit.Services.Pam.Governance.Api.Endpoints.Handlers;
using Bit.Services.Pam.Governance.Api.Models.Request;
using Microsoft.AspNetCore.Mvc;

namespace Bit.Services.Pam.Governance.Api.Endpoints;

/// <summary>
/// The <c>organizations/{orgId}/pam/governance</c> resource: organization-wide, ids-and-numbers-only aggregates for
/// the Privileged Controls governance dashboard, authorized by <see cref="ViewGovernanceRequirement"/>.
/// </summary>
internal static class GovernanceEndpoints
{
    public static RouteGroupBuilder MapGovernanceEndpoints(this RouteGroupBuilder group)
    {
        group.WithTags("Governance");
        group.RequireAuthorization(new AuthorizeAttribute<ViewGovernanceRequirement>());

        group.MapGet("summary",
                (GovernanceEndpointsHandler handler, [FromRoute] Guid orgId, [AsParameters] GovernanceRangeRequestModel range) =>
                    handler.GetSummary(orgId, range))
            .WithName("Pam_Governance_GetSummary");

        group.MapGet("coverage/collections",
                (GovernanceEndpointsHandler handler, [FromRoute] Guid orgId, [AsParameters] GovernanceCoverageRequestModel request) =>
                    handler.GetCollectionCoverage(orgId, request))
            .WithName("Pam_Governance_GetCollectionCoverage");

        group.MapGet("gating-gaps",
                (GovernanceEndpointsHandler handler, [FromRoute] Guid orgId, [AsParameters] GovernancePageRequestModel request) =>
                    handler.GetGatingGaps(orgId, request))
            .WithName("Pam_Governance_GetGatingGaps");

        group.MapGet("activity",
                (GovernanceEndpointsHandler handler, [FromRoute] Guid orgId, [AsParameters] GovernanceActivityRequestModel request) =>
                    handler.GetActivity(orgId, request))
            .WithName("Pam_Governance_GetActivity");

        group.MapGet("rule-changes",
                (GovernanceEndpointsHandler handler, [FromRoute] Guid orgId, [AsParameters] GovernanceRuleChangesRequestModel request) =>
                    handler.GetRuleChanges(orgId, request))
            .WithName("Pam_Governance_GetRuleChanges");

        return group;
    }
}
