using Bit.OrganizationAuthorization;
using Bit.Services.Pam.Governance.Api.Authorization;
using Bit.Services.Pam.Governance.Api.Endpoints.Handlers;
using Microsoft.AspNetCore.Mvc;

namespace Bit.Services.Pam.Governance.Api.Endpoints;

/// <summary>
/// The <c>organizations/{orgId}/governance-coverage</c> resource: organization-wide, counts-and-ids-only reads for the
/// Privileged Controls Coverage page, authorized by <see cref="ViewGovernanceRequirement"/>.
/// </summary>
internal static class GovernanceEndpoints
{
    public static RouteGroupBuilder MapGovernanceEndpoints(this RouteGroupBuilder group)
    {
        group.WithTags("Governance");
        group.RequireAuthorization(new AuthorizeAttribute<ViewGovernanceRequirement>());

        group.MapGet("summary",
                (GovernanceEndpointsHandler handler, [FromRoute] Guid orgId) => handler.GetSummary(orgId))
            .WithName("Pam_Governance_GetSummary");

        group.MapGet("gating-gaps",
                (GovernanceEndpointsHandler handler, [FromRoute] Guid orgId) => handler.GetGatingGaps(orgId))
            .WithName("Pam_Governance_GetGatingGaps");

        return group;
    }
}
