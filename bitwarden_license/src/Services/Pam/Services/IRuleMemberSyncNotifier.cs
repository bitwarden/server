namespace Bit.Services.Pam.Services;

/// <summary>
/// Pushes <c>SyncVault</c> to every confirmed member who can reach a collection, so their clients resync after an
/// access rule gates or un-gates it. The rule commands bump the members' account revision date, but a connected
/// client only learns of that through a push; without one, a browser extension keeps showing the old gated or
/// ungated copy of an item until its next scheduled sync.
/// </summary>
public interface IRuleMemberSyncNotifier
{
    /// <summary>
    /// Notifies the members of <paramref name="collectionIds"/>, directly or through a group. A failure to push is
    /// logged and does not throw: the rule change has already been committed.
    /// </summary>
    Task NotifyCollectionMembersAsync(Guid organizationId, IReadOnlyCollection<Guid> collectionIds);
}
