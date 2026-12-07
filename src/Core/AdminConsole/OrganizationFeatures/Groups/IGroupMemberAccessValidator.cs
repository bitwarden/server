using Bit.Core.AdminConsole.Utilities.v2;
using Bit.Core.Entities;

namespace Bit.Core.AdminConsole.OrganizationFeatures.Groups;

public interface IGroupMemberAccessValidator
{
    /// <summary>
    /// Checks that each member id has a matching member in the organization.
    /// </summary>
    /// <param name="members">The members loaded for <paramref name="memberIds"/>.</param>
    /// <returns><c>null</c> when valid, otherwise the <see cref="Error"/> describing why it is not.</returns>
    Error? Validate(Guid organizationId, ICollection<Guid> memberIds, ICollection<OrganizationUser> members);
}
