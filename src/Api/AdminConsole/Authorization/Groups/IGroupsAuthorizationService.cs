using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Utilities.v2;
using Bit.Core.AdminConsole.Utilities.v2.Results;
using Bit.Core.Models.Data;

namespace Bit.Api.AdminConsole.Authorization.Groups;

/// <summary>
/// Checks if the caller can create or update a group.
/// </summary>
public interface IGroupsAuthorizationService
{
    /// <summary>
    /// Checks if the caller can create a group with access to the posted collections.
    /// </summary>
    /// <param name="organizationId">The ID of the organization that will own the group.</param>
    /// <param name="postedCollectionIds">The IDs of the collections the client sent.</param>
    /// <returns>An error, or null if the caller is authorized.</returns>
    Task<Error?> AuthorizeCreateAsync(Guid organizationId, IReadOnlyCollection<Guid> postedCollectionIds);

    /// <summary>
    /// Checks if the caller can update the group's collection access and members.
    /// </summary>
    /// <param name="organizationId">The ID of the organization that owns the group.</param>
    /// <param name="group">The group to update.</param>
    /// <param name="postedCollections">The collection access the client sent.</param>
    /// <param name="postedUserIds">The organization user IDs the client sent.</param>
    /// <returns>
    /// An error, or the collection access to save. This is the posted access plus the current access that the caller
    /// cannot change.
    /// </returns>
    Task<CommandResult<List<CollectionAccessSelection>>> AuthorizeUpdateAsync(
        Guid organizationId,
        Group group,
        IReadOnlyCollection<CollectionAccessSelection> postedCollections,
        IReadOnlyCollection<Guid> postedUserIds);
}
