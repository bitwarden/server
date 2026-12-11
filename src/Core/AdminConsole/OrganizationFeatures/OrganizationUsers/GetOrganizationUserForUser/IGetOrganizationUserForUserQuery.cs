using Bit.Core.Entities;
using Bit.Core.Enums;

namespace Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.GetOrganizationUserForUser;

public interface IGetOrganizationUserForUserQuery
{
    /// <summary>
    /// Gets the <paramref name="user"/>'s membership in the organization.
    /// A member linked to the user by <see cref="User.Id"/> is returned as is. Otherwise, an
    /// <see cref="OrganizationUserStatusType.Invited"/> member, which isn't linked to a <see cref="User"/> yet, is
    /// found by <see cref="User.Email"/> once the user has signed in through the organization's SSO. A member in any
    /// other status found by Email is ignored.
    /// </summary>
    Task<OrganizationUser?> GetAsync(Guid organizationId, User user);

    /// <summary>
    /// Same as <see cref="GetAsync(Guid, User)"/>, for callers that only have the user's id. Loads the
    /// <see cref="User"/> only when no member is linked by <paramref name="userId"/>.
    /// </summary>
    Task<OrganizationUser?> GetAsync(Guid organizationId, Guid userId);
}
