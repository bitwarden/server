using Bit.Api.AdminConsole.Authorization;
using Bit.Core.Context;
using Bit.Core.Enums;
using Bit.Core.Models.Data;

namespace Bit.Services.Pam.Governance.Api.Authorization;

/// <summary>
/// Requires access to the organization's governance reports: an Owner, an Admin, or a Custom user holding
/// <see cref="Permissions.AccessReports"/>. Deliberately no narrower: the figures are organization-wide, so the caller
/// needs neither collection access nor <see cref="Permissions.ManageAccessRules"/> nor
/// <see cref="Permissions.AccessEventLogs"/>. Providers are not authorized, as on the sibling PAM routes.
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
