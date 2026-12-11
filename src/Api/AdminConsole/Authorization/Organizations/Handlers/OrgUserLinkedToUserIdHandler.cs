using Bit.Core;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.GetOrganizationUserForUser;
using Bit.Core.Enums;
using Bit.Core.Services;
using Bitwarden.Server.Sdk.Features;
using Microsoft.AspNetCore.Authorization;

namespace Bit.Api.AdminConsole.Authorization;

/// <summary>
/// Requires that the current user is a member of the organization in the route.
/// This performs a direct database lookup rather than relying on JWT claims.
/// WARNING: DO NOT EXPAND THIS TO NEW ROUTES - SEE REMARKS BELOW
/// </summary>
/// <remarks>
/// This requirement only supports existing routes that query the database by UserId + OrganizationId to check membership.
/// This is not recommended - check JWT claims for confirmed members using <see cref="IOrganizationRequirement"/>
/// (e.g. <c>[Authorize&lt;MemberRequirement&gt;]</c>) or create a more specific requirement for your situation.
/// However, we have to support this logic on existing routes due to the invalid SSO JIT provisioning bug (PM-34092).
/// This requirement should be deleted when that bug is resolved.
/// </remarks>
public class OrgUserLinkedToUserIdRequirement : IAuthorizationRequirement;

public class OrgUserLinkedToUserIdHandler(
    IHttpContextAccessor httpContextAccessor,
    IGetOrganizationUserForUserQuery getOrganizationUserForUserQuery,
    IUserService userService,
    IFeatureService featureService)
    : AuthorizationHandler<OrgUserLinkedToUserIdRequirement>
{
    private static readonly OrganizationUserStatusType[] _allowedStatuses =
    [
        OrganizationUserStatusType.Invited,
        OrganizationUserStatusType.Accepted,
        OrganizationUserStatusType.Confirmed
    ];

    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        OrgUserLinkedToUserIdRequirement requirement)
    {
        var httpContext = httpContextAccessor.HttpContext
            ?? throw new InvalidOperationException("This handler requires an HTTP context.");

        var userId = userService.GetProperUserId(httpContext.User);
        if (userId is null)
        {
            return;
        }

        var orgId = httpContext.GetOrganizationId();
        var orgUser = await getOrganizationUserForUserQuery.GetAsync(orgId, userId.Value);
        if (orgUser is null)
        {
            return;
        }

        if (featureService.IsEnabled(FeatureFlagKeys.SsoJitProvisionValidOrgUser) &&
            !_allowedStatuses.Contains(orgUser.Status))
        {
            return;
        }

        context.Succeed(requirement);
    }
}
