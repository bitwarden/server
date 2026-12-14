using Bit.Core.Enums;
using Bit.Core.Repositories;

namespace Bit.Core.Vault.Queries;

public class DefaultUserCollectionOwnershipQuery(
    ICollectionRepository collectionRepository,
    ICollectionCipherRepository collectionCipherRepository) : IDefaultUserCollectionOwnershipQuery
{
    public async Task<HashSet<Guid>> GetOwnedDefaultCollectionIdsAsync(Guid userId)
    {
        return (await collectionRepository.GetManyByUserIdAsync(userId))
            .Where(c => c.Type == CollectionType.DefaultUserCollection)
            .Select(c => c.Id)
            .ToHashSet();
    }

    public async Task<bool> AnyCipherIsPersonalToAnotherMemberAsync(Guid userId, IEnumerable<Guid> cipherIds)
    {
        var collectionCiphers = await collectionCipherRepository.GetManyByCipherIdsAsync(cipherIds);
        if (collectionCiphers.Count == 0)
        {
            return false;
        }

        var collectionTypes = (await collectionRepository.GetManyByManyIdsAsync(
                collectionCiphers.Select(cc => cc.CollectionId).Distinct()))
            .ToDictionary(c => c.Id, c => c.Type);

        var defaultOnlyCiphers = collectionCiphers
            .Where(cc => collectionTypes.ContainsKey(cc.CollectionId))
            .GroupBy(cc => cc.CipherId)
            .Where(g => g.All(cc => collectionTypes[cc.CollectionId] == CollectionType.DefaultUserCollection))
            .ToList();

        if (defaultOnlyCiphers.Count == 0)
        {
            return false;
        }

        var ownedDefaultCollectionIds = await GetOwnedDefaultCollectionIdsAsync(userId);
        return defaultOnlyCiphers.Any(g => g.Any(cc => !ownedDefaultCollectionIds.Contains(cc.CollectionId)));
    }
}
