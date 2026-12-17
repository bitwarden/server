using Bit.Core.Enums;
using Bit.Core.Repositories;
using Bit.Core.Vault.Repositories;
using Bit.Pam.Repositories;
using Bit.Services.Pam.Governance.Models;

namespace Bit.Services.Pam.Governance.Services;

/// <inheritdoc cref="IGovernanceInventoryLoader"/>
/// <remarks>
/// Four reads, none per item. The item read is the heavy one: <c>ICipherRepository</c> has no id-only read, so the
/// encrypted payloads are loaded and dropped. That is the v1 scalability limit; an id-and-deleted-date stored procedure
/// would remove it.
/// </remarks>
public class GovernanceInventoryLoader : IGovernanceInventoryLoader
{
    private readonly ICollectionRepository _collectionRepository;
    private readonly IAccessRuleRepository _accessRuleRepository;
    private readonly ICollectionCipherRepository _collectionCipherRepository;
    private readonly ICipherRepository _cipherRepository;

    public GovernanceInventoryLoader(
        ICollectionRepository collectionRepository,
        IAccessRuleRepository accessRuleRepository,
        ICollectionCipherRepository collectionCipherRepository,
        ICipherRepository cipherRepository)
    {
        _collectionRepository = collectionRepository;
        _accessRuleRepository = accessRuleRepository;
        _collectionCipherRepository = collectionCipherRepository;
        _cipherRepository = cipherRepository;
    }

    public async Task<GovernanceInventory> LoadAsync(Guid organizationId)
    {
        var collectionsTask = _collectionRepository.GetManyByOrganizationIdAsync(organizationId);
        var rulesTask = _accessRuleRepository.GetManyDetailsByOrganizationIdAsync(organizationId);
        var collectionCiphersTask = _collectionCipherRepository.GetManyByOrganizationIdAsync(organizationId);
        var ciphersTask = _cipherRepository.GetManyByOrganizationIdAsync(organizationId);
        await Task.WhenAll(collectionsTask, rulesTask, collectionCiphersTask, ciphersTask);

        var collections = collectionsTask.Result;
        var collectionsByCipher = collectionCiphersTask.Result
            .GroupBy(cc => cc.CipherId)
            .ToDictionary(g => g.Key, g => g.Select(cc => cc.CollectionId).Distinct().ToList());

        // The trash is not part of the inventory. A collection link outlives its item's soft delete.
        var byCipher = new Dictionary<Guid, IReadOnlyList<Guid>>();
        foreach (var cipher in ciphersTask.Result.Where(c => c.DeletedDate is null))
        {
            byCipher[cipher.Id] = collectionsByCipher.TryGetValue(cipher.Id, out var ids) ? ids : [];
        }

        return new GovernanceInventory(
            collections.Select(c => c.Id).ToList(),
            collections.Where(c => c.Type == CollectionType.SharedCollection).Select(c => c.Id).ToHashSet(),
            rulesTask.Result.ToList(),
            byCipher);
    }
}
