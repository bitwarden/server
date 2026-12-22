using Bit.Core.AdminConsole.Utilities.v2.Results;

namespace Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.BulkEnableSecretsManager;

public interface IBulkEnableSecretsManagerCommand
{
    /// <summary>
    /// Grants Secrets Manager access to the requested members of the request's organization.
    /// </summary>
    /// <remarks>
    /// Members that are missing, belong to another organization, already have access, or are revoked are reported
    /// individually rather than failing the request. Adding seats is all-or-nothing because the subscription is
    /// updated once for every member granted. A failed subscription update throws, and nobody is granted access.
    /// </remarks>
    /// <returns>
    /// A result for each distinct requested id, or the seat error, in which case nobody is granted access.
    /// </returns>
    Task<CommandResult<ICollection<BulkCommandResult>>> BulkEnableSecretsManagerAsync(
        BulkEnableSecretsManagerRequest request);
}
