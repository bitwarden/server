using Bit.Api.AdminConsole.Authorization;
using Bit.Core.Context;
using Bit.Core.Enums;
using Bit.Core.Models.Data;

namespace Bit.Services.Pam.Governance.Api.Authorization;

/// <summary>
/// Requires an Owner, an Admin, or a Custom user holding <see cref="Permissions.AccessReports"/>. The governance
/// figures are organization-wide ids and counts, so no collection access or other PAM permission is needed. Providers
/// are not authorized.
/// </summary>
public class ViewGovernanceRequirement : IOrganizationRequirement
{
    public Task<bool> AuthorizeAsync(CurrentContextOrganization? organizationClaims,
        Func<Task<bool>> isProviderUserForOrg)
    {
        var authorized = organizationClaims is
        { Type: OrganizationUserType.Owner }
            or { Type: OrganizationUserType.Admin }
            or { Type: OrganizationUserType.Custom, Permissions.AccessReports: true };

        return Task.FromResult(authorized);
    }
}
