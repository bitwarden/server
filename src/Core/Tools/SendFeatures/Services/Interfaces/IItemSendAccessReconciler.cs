namespace Bit.Core.Tools.SendFeatures.Services.Interfaces;

/// <summary>
/// Deletes item-type Sends whose owner no longer has the access needed to share the referenced cipher.
/// </summary>
/// <remarks>
/// Permission changes that can remove access follow a two-step pattern: capture the users who could be affected
/// before the write, then reconcile them after it. Reconciliation checks each owner's current access, so the captured
/// set only needs to be a superset of the users who lost access.
/// </remarks>
public interface IItemSendAccessReconciler
{
    /// <summary>
    /// Re-checks the item-type Sends owned by the given users and deletes those the owner can no longer share.
    /// </summary>
    /// <param name="userIds">The owners to reconcile.</param>
    Task ReconcileForUsersAsync(IEnumerable<Guid> userIds);

    /// <summary>
    /// Re-checks the item-type Sends owned by the users behind the given organization users.
    /// </summary>
    /// <param name="organizationUserIds">The organization users to reconcile. Organization users that no longer exist are ignored.</param>
    Task ReconcileForOrganizationUsersAsync(IEnumerable<Guid> organizationUserIds);

    /// <summary>
    /// Re-checks every item-type Sends in batches and deletes those the owner can no longer share.
    /// </summary>
    /// <param name="batchSize">The number of Sends to load per batch.</param>
    /// <returns>The number of Sends deleted.</returns>
    Task<int> ReconcileAllAsync(int batchSize = 500);

    /// <summary>
    /// Captures the users with access to any of the given collections, through direct or group membership.
    /// </summary>
    Task<ICollection<Guid>> GetUserIdsWithCollectionAccessAsync(IEnumerable<Guid> collectionIds);

    /// <summary>
    /// Captures the users with access to any of the given ciphers, through the collections that contain them.
    /// </summary>
    Task<ICollection<Guid>> GetUserIdsWithCipherAccessAsync(IEnumerable<Guid> cipherIds);

    /// <summary>
    /// Captures the users of an organization, including those with implicit access to all of its collections.
    /// </summary>
    Task<ICollection<Guid>> GetUserIdsInOrganizationAsync(Guid organizationId);
}
