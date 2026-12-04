using Bit.Core.AdminConsole.Utilities.v2.Results;
using Bit.Core.Entities;

namespace Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.BulkEnableSecretsManager;

public interface IBulkEnableSecretsManagerValidator
{
    /// <summary>
    /// Checks whether each requested member can be granted Secrets Manager access.
    /// </summary>
    /// <returns>
    /// A result per requested id: the member when it can be granted access, otherwise the reason it cannot.
    /// </returns>
    ICollection<BulkCommandResult<OrganizationUser>> Validate(BulkEnableSecretsManagerRequest request);
}
