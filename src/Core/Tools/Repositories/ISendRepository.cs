#nullable enable

using Bit.Core.Repositories;
using Bit.Core.Tools.Entities;

namespace Bit.Core.Tools.Repositories;

/// <summary>
/// Service for saving and loading <see cref="Send"/>s in persistent storage.
/// </summary>
public interface ISendRepository : IRepository<Send, Guid>
{
    /// <summary>
    /// Loads all <see cref="Send"/>s created by a user.
    /// </summary>
    /// <param name="userId">
    /// Identifies the user.
    /// </param>
    /// <returns>
    /// A task that completes once the <see cref="Send"/>s have been loaded.
    /// The task's result contains the loaded <see cref="Send"/>s.
    /// </returns>
    Task<ICollection<Send>> GetManyByUserIdAsync(Guid userId);

    /// <summary>
    /// Loads all <see cref="Send"/>s owned by an organization.
    /// </summary>
    /// <param name="organizationId">
    /// Identifies the organization.
    /// </param>
    /// <returns>
    /// A task that completes once the <see cref="Send"/>s have been loaded.
    /// The task's result contains the loaded <see cref="Send"/>s.
    /// </returns>
    Task<ICollection<Send>> GetManyByOrganizationIdAsync(Guid organizationId);

    /// <summary>
    /// Loads <see cref="Send"/>s scheduled for deletion.
    /// </summary>
    /// <param name="deletionDateBefore">
    /// Load sends whose <see cref="Send.DeletionDate" /> is &lt; this date.
    /// </param>
    /// <returns>
    /// A task that completes once the <see cref="Send"/>s have been loaded.
    /// The task's result contains the loaded <see cref="Send"/>s.
    /// </returns>
    Task<ICollection<Send>> GetManyByDeletionDateAsync(DateTime deletionDateBefore);

    /// <summary>
    /// Loads file-type <see cref="Send"/>s created by a user.
    /// </summary>
    /// <param name="userId">
    /// Identifies the user.
    /// </param>
    /// <returns>
    /// A task that completes once the <see cref="Send"/>s have been loaded.
    /// The task's result contains the loaded file-type <see cref="Send"/>s.
    /// </returns>
    Task<ICollection<Send>> GetManyFileSendsByUserIdAsync(Guid userId);

    /// <summary>
    /// Loads file-type <see cref="Send"/>s owned by an organization.
    /// </summary>
    /// <param name="organizationId">
    /// Identifies the organization.
    /// </param>
    /// <returns>
    /// A task that completes once the <see cref="Send"/>s have been loaded.
    /// The task's result contains the loaded file-type <see cref="Send"/>s.
    /// </returns>
    Task<ICollection<Send>> GetManyFileSendsByOrganizationIdAsync(Guid organizationId);

    /// <summary>
    /// Updates encrypted data for sends during a key rotation
    /// </summary>
    /// <param name="userId">The user that initiated the key rotation</param>
    /// <param name="sends">A list of sends with updated data</param>
    DatabaseTransactionAction UpdateForKeyRotation(Guid userId,
        IEnumerable<Send> sends);

    /// <summary>
    /// Updates the 'Disabled' field for Sends by IDs in bulk
    /// </summary>
    /// <param name="ids">A list of Send IDs to update</param>
    /// <param name="disabled">The value to set the 'Disabled' field to</param>
    Task UpdateManyDisabledAsync(IEnumerable<Guid> ids, bool disabled);

    /// <summary>
    /// Fetches the IDs of all <see cref="Send"/>ss of all Users that are members of an Organization
    /// </summary>
    /// <param name="organizationId">The ID of the organization to fetch Sends for</param>
    Task<IEnumerable<Guid>> GetIdsByOrganizationIdAsync(Guid organizationId);

    /// <summary>
    /// Load <see cref="Send"/>s in bulk by IDs
    /// </summary>
    /// <param name="ids">The IDs of the <see cref="Send"/>ss to load</param>
    /// <returns></returns>
    Task<ICollection<Send>> GetManyByIdsAsync(IEnumerable<Guid> ids);

    /// <summary>
    /// Loads item-type <see cref="Send"/>s whose <see cref="Send.CipherId"/> references a cipher that no longer exists.
    /// </summary>
    /// <returns>
    /// A task that completes once the <see cref="Send"/>s have been loaded. The <see cref="Send"/>s are not decrypted,
    /// because the caller only deletes them.
    /// </returns>
    Task<ICollection<Send>> GetManyItemSendsWithDeletedCipherAsync();

    /// <summary>
    /// Loads a page of item-type <see cref="Send"/>s that have an owner, ordered by ID.
    /// </summary>
    /// <param name="afterId">
    /// Only load <see cref="Send"/>s whose ID is greater than this value. Pass <see langword="null"/> for the first page.
    /// </param>
    /// <param name="take">The maximum number of <see cref="Send"/>s to load.</param>
    /// <returns>
    /// A task that completes once the <see cref="Send"/>s have been loaded.
    /// The task's result contains the loaded <see cref="Send"/>s in ascending ID order.
    /// </returns>
    /// <remarks>
    /// Returned <see cref="Send"/>s are not decrypted. Callers should read only <see cref="Send.Id"/>,
    /// <see cref="Send.UserId"/>, and <see cref="Send.Data"/> from them.
    /// </remarks>
    Task<ICollection<Send>> GetManyItemSendsPageAsync(Guid? afterId, int take);

    /// <summary>
    /// Loads all item-type <see cref="Send"/>s owned by any of the given users in a single call.
    /// </summary>
    /// <param name="userIds">
    /// Identifies the users. Duplicate IDs do not duplicate the returned <see cref="Send"/>s.
    /// </param>
    /// <returns>
    /// A task that completes once the <see cref="Send"/>s have been loaded.
    /// The task's result contains the loaded <see cref="Send"/>s.
    /// </returns>
    /// <remarks>
    /// Returned <see cref="Send"/>s are not decrypted. Callers should read only <see cref="Send.Id"/>,
    /// <see cref="Send.UserId"/>, and <see cref="Send.Data"/> from them.
    /// </remarks>
    Task<ICollection<Send>> GetManyItemSendsByUserIdsAsync(IEnumerable<Guid> userIds);
}
