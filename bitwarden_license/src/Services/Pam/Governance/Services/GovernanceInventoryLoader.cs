using Bit.Core.Enums;
using Bit.Core.Repositories;
using Bit.Core.Vault.Repositories;
using Bit.Pam.Repositories;
using Bit.Services.Pam.Governance.Models;

namespace Bit.Services.Pam.Governance.Services;

/// <inheritdoc cref="IGovernanceInventoryLoader"/>
/// <remarks>
/// Four reads, none per item. The item read is the heavy one: <c>ICipherRepository</c> has no id-only read, so the
/// encrypted payloads are loaded and dropped, never decrypted. That is the v1 scalability limit; an id-and-deleted-date
/// read would remove it.
/// </remarks>
public class GovernanceInventoryLoader(
    ICollectionRepository collectionRepository,
    IAccessRuleRepository accessRuleRepository,
    ICollectionCipherRepository collectionCipherRepository,
    ICipherRepository cipherRepository) : IGovernanceInventoryLoader
{
    public async Task<GovernanceInventory> LoadAsync(Guid organizationId)
    {
        var collectionsTask = collectionRepository.GetManyByOrganizationIdAsync(organizationId);
        var rulesTask = accessRuleRepository.GetManyDetailsByOrganizationIdAsync(organizationId);
        var collectionCiphersTask = collectionCipherRepository.GetManyByOrganizationIdAsync(organizationId);
        var ciphersTask = cipherRepository.GetManyByOrganizationIdAsync(organizationId);
        await Task.WhenAll(collectionsTask, rulesTask, collectionCiphersTask, ciphersTask);

        var collectionIdsByCipher = collectionCiphersTask.Result
            .GroupBy(cc => cc.CipherId)
            .ToDictionary(g => g.Key, g => g.Select(cc => cc.CollectionId).Distinct().ToList());

        // The trash is not part of the inventory. A collection link outlives its item's soft delete.
        var byCipher = new Dictionary<Guid, IReadOnlyList<Guid>>();
        foreach (var cipher in ciphersTask.Result.Where(c => c.DeletedDate is null))
        {
            byCipher[cipher.Id] = collectionIdsByCipher.TryGetValue(cipher.Id, out var ids) ? ids : [];
        }

        return new GovernanceInventory(
            collectionsTask.Result
                .Where(c => c.Type == CollectionType.SharedCollection)
                .Select(c => c.Id)
                .ToHashSet(),
            rulesTask.Result.ToList(),
            byCipher);
    }
}
