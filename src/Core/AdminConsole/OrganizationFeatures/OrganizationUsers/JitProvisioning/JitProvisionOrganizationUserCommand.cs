using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Repositories;

namespace Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.JitProvisioning;

public class JitProvisionOrganizationUserCommand(
    IOrganizationUserRepository organizationUserRepository,
    TimeProvider timeProvider) : IJitProvisionOrganizationUserCommand
{
    public async Task<OrganizationUser> RunAsync(Guid organizationId, string email)
    {
        var organizationUser = OrganizationUser.CreateInvited(organizationId, email, OrganizationUserType.User,
            creationDate: timeProvider.GetUtcNow());

        await organizationUserRepository.CreateAsync(organizationUser);

        return organizationUser;
    }
}
