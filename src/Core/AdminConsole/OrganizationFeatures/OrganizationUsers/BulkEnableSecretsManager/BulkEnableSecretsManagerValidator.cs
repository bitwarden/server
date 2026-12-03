using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Utilities.v2.Results;
using Bit.Core.Entities;
using Bit.Core.Enums;

namespace Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.BulkEnableSecretsManager;

public class BulkEnableSecretsManagerValidator : IBulkEnableSecretsManagerValidator
{
    public ICollection<BulkCommandResult<OrganizationUser>> Validate(BulkEnableSecretsManagerRequest request) =>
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
            { AccessSecretsManager: true } => new AlreadyHasSecretsManagerAccess(),
            { Status: OrganizationUserStatusType.Revoked } => new CannotGrantSecretsManagerToRevokedUser(),
            _ => organizationUser
        };
}
