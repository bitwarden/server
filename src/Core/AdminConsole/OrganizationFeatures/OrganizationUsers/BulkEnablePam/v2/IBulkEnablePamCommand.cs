using Bit.Core.AdminConsole.Utilities.v2.Results;

namespace Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.BulkEnablePam.v2;

public interface IBulkEnablePamCommand
{
    /// <summary>
    /// Grants Privileged Controls access to the requested members of the request's organization.
    /// </summary>
    /// <remarks>
    /// Members that are missing, belong to another organization, already have access, or are revoked are reported
    /// individually rather than failing the request, as is every member when the organization does not use
    /// Privileged Controls. The seat reservation is all-or-nothing because it is made once for every member granted.
    /// </remarks>
    /// <returns>
    /// A result for each distinct requested id, or the seat reservation error, in which case nobody is granted access.
    /// </returns>
    Task<CommandResult<ICollection<BulkCommandResult>>> BulkEnablePamAsync(BulkEnablePamRequest request);
}
