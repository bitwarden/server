using Bit.Api.AdminConsole.Authorization;
using Bit.Core.AdminConsole.AbilitiesCache;
using Bit.Core.Exceptions;

namespace Bit.Services.Pam.Governance.Api.Endpoints.Filters;

/// <summary>
/// Withdraws the governance routes from an organization that is disabled or whose plan does not include Privileged
/// Controls, as a 404 so the route does not reveal the plan. Runs after authorization, so a caller who may not read
/// the organization's reports never learns its entitlement.
/// </summary>
/// <remarks>
/// Reads the organization ability cache, which plan and license changes update.
/// </remarks>
public class GovernanceEntitlementEndpointFilter(IOrganizationAbilityCacheService organizationAbilityCacheService)
    : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var organizationId = context.HttpContext.GetOrganizationId();
        var ability = await organizationAbilityCacheService.GetOrganizationAbilityAsync(organizationId);
        if (ability is not { Enabled: true, UsePam: true })
        {
            throw new NotFoundException();
        }

        return await next(context);
    }
}
