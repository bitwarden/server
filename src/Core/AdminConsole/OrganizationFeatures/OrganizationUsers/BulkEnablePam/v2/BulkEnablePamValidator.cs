using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.UpdateUser.v2;
using Bit.Core.AdminConsole.Utilities.v2.Results;
using Bit.Core.Entities;
using Bit.Core.Enums;

namespace Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.BulkEnablePam.v2;

public class BulkEnablePamValidator : IBulkEnablePamValidator
{
    public ICollection<BulkCommandResult<OrganizationUser>> Validate(BulkEnablePamRequest request) =>
        request.OrganizationUsers
            .Select(entry => new BulkCommandResult<OrganizationUser>(entry.Key,
                Validate(request.Organization, entry.Value)))
            .ToList();

    private static CommandResult<OrganizationUser> Validate(Organization organization,
        OrganizationUser? organizationUser) =>
        organizationUser switch
        {
            null => new OrganizationUserNotFound(),
            _ when organizationUser.OrganizationId != organization.Id => new OrganizationUserNotFound(),
            // Access on an organization without PAM would be inert: claim emission ANDs AccessPam with UsePam.
            _ when !organization.UsePam => new PamNotEnabled(),
            { AccessPam: true } => new AlreadyHasPamAccess(),
            { Status: OrganizationUserStatusType.Revoked } => new CannotGrantPamToRevokedUser(),
            _ => organizationUser
        };
}
