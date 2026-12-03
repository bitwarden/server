using Bit.Core.AdminConsole.Utilities.v2.Results;
using Bit.Core.Entities;

namespace Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.BulkEnablePam.v2;

public interface IBulkEnablePamValidator
{
    /// <summary>
    /// Checks whether each requested member can be granted Privileged Controls access.
    /// </summary>
    /// <returns>
    /// A result per requested id: the member when it can be granted access, otherwise the reason it cannot.
    /// </returns>
    ICollection<BulkCommandResult<OrganizationUser>> Validate(BulkEnablePamRequest request);
}
