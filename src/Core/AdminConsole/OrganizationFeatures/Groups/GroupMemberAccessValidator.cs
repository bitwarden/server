using Bit.Core.AdminConsole.Utilities.v2;
using Bit.Core.Entities;

namespace Bit.Core.AdminConsole.OrganizationFeatures.Groups;

public class GroupMemberAccessValidator : IGroupMemberAccessValidator
{
    public Error? Validate(Guid organizationId, ICollection<Guid> memberIds, ICollection<OrganizationUser> members)
    {
        var organizationMemberIds = members
            .Where(m => m.OrganizationId == organizationId)
            .Select(m => m.Id)
            .ToHashSet();

        if (memberIds.Any(id => !organizationMemberIds.Contains(id)))
        {
            return new MemberNotFound();
        }

        return null;
    }
}
