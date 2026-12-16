using Bit.Core.Entities;
using Bit.Core.Enums;

namespace Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.JitProvisioning;

public interface IJitProvisionOrganizationUserCommand
{
    /// <summary>
    /// Creates an <see cref="OrganizationUserStatusType.Invited"/> member for a new user signing in through SSO
    /// who has no membership in the organization yet. The member is moved to Accepted later in the SSO flow.
    /// Performs no validation (e.g. seats, existing membership); callers are responsible for that.
    /// </summary>
    Task<OrganizationUser> RunAsync(Guid organizationId, string email);
}
