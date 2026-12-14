namespace Bit.Core.Vault.Queries;

/// <summary>
/// Answers who owns a default user collection ("My Items") and which ciphers are personal to another member.
/// </summary>
public interface IDefaultUserCollectionOwnershipQuery
{
    /// <summary>
    /// Returns the ids of the default user collections the user is assigned to.
    /// </summary>
    Task<HashSet<Guid>> GetOwnedDefaultCollectionIdsAsync(Guid userId);

    /// <summary>
    /// Returns true if any of the ciphers is personal to another member: every collection the cipher is in is a
    /// default user collection, and at least one of them is not owned by the user. A cipher that is also in a shared
    /// collection, or in no collection, is not personal. Resolves all ciphers with one lookup per repository.
    /// </summary>
    Task<bool> AnyCipherIsPersonalToAnotherMemberAsync(Guid userId, IEnumerable<Guid> cipherIds);
}
