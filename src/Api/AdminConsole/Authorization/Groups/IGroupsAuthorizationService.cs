using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Utilities.v2;
using Bit.Core.AdminConsole.Utilities.v2.Results;
using Bit.Core.Models.Data;

namespace Bit.Api.AdminConsole.Authorization.Groups;

/// <summary>
/// Decides if the caller can create or update a group, including its collection access and its members.
/// </summary>
public interface IGroupsAuthorizationService
{
    /// <summary>
    /// Determines if the caller can create a group with access to the posted collections.
    /// </summary>
    /// <param name="organizationId">The ID of the organization that will own the group.</param>
    /// <param name="postedCollectionIds">The IDs of the collections the client sent.</param>
    /// <returns>An error if the caller is not authorized, or null if they are.</returns>
    Task<Error?> AuthorizeCreateAsync(Guid organizationId, IReadOnlyCollection<Guid> postedCollectionIds);

    /// <summary>
    /// Determines if the caller can update the group's collection access and its members.
    /// </summary>
    /// <param name="organizationId">The ID of the organization that must own the group.</param>
    /// <param name="group">The group to update.</param>
    /// <param name="postedCollections">The collection access the client sent.</param>
    /// <param name="postedUserIds">The organization user IDs the client sent.</param>
    /// <returns>
    /// An error if the caller is not authorized. Otherwise, the full collection access to save: the posted access, plus
    /// the group's current access that the caller cannot change. Clients do not send that access, so leaving it out
    /// would remove it.
    /// </returns>
    Task<CommandResult<List<CollectionAccessSelection>>> AuthorizeUpdateAsync(
        Guid organizationId,
        Group group,
        IReadOnlyCollection<CollectionAccessSelection> postedCollections,
        IReadOnlyCollection<Guid> postedUserIds);
}
