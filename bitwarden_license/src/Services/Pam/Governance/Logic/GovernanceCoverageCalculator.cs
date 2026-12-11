using Bit.Services.Pam.Governance.Models;

namespace Bit.Services.Pam.Governance.Logic;

/// <summary>
/// The coverage figures, as pure functions of the inventory. Collections are counted over the shared collections only;
/// items over every live organization item. An item is governed when <em>any</em> of its collections is, so an item
/// with a gating gap still counts as governed; <see cref="GatingGapFinder"/> reports those separately.
/// </summary>
public static class GovernanceCoverageCalculator
{
    public static GovernanceCoverage Calculate(GovernanceInventory inventory, IReadOnlySet<Guid> sensitiveCipherIds)
    {
        var governed = new GovernedCollections(inventory.Rules);

        var itemCounts = new Dictionary<Guid, int>();
        var sensitiveCounts = new Dictionary<Guid, int>();
        var itemsGoverned = 0;
        var itemsSensitive = 0;
        var itemsSensitiveAndUngoverned = 0;

        foreach (var (cipherId, collectionIds) in inventory.CollectionIdsByCipherId)
        {
            var sensitive = sensitiveCipherIds.Contains(cipherId);
            var isGoverned = collectionIds.Any(governed.IsGoverned);

            itemsGoverned += isGoverned ? 1 : 0;
            itemsSensitive += sensitive ? 1 : 0;
            itemsSensitiveAndUngoverned += sensitive && !isGoverned ? 1 : 0;

            foreach (var collectionId in collectionIds)
            {
                itemCounts[collectionId] = itemCounts.GetValueOrDefault(collectionId) + 1;
                if (sensitive)
                {
                    sensitiveCounts[collectionId] = sensitiveCounts.GetValueOrDefault(collectionId) + 1;
                }
            }
        }

        var collections = inventory.SharedCollectionIds
            .Select(id => new CollectionCoverage(
                id,
                itemCounts.GetValueOrDefault(id),
                governed.IsGoverned(id),
                governed.IsCoveredOnlyByDisabledRule(id),
                sensitiveCounts.GetValueOrDefault(id)))
            .OrderByDescending(c => c.SensitiveItemCount)
            .ThenByDescending(c => c.ItemCount)
            .ThenBy(c => c.CollectionId)
            .ToList();

        var enabledRules = inventory.Rules.Where(r => r.Enabled).ToList();

        return new GovernanceCoverage(
            CollectionsTotal: collections.Count,
            CollectionsGoverned: collections.Count(c => c.Governed),
            CollectionsCoveredOnlyByDisabledRule: collections.Count(c => c.CoveredOnlyByDisabledRule),
            ItemsTotal: inventory.CollectionIdsByCipherId.Count,
            ItemsGoverned: itemsGoverned,
            ItemsSensitive: itemsSensitive,
            ItemsSensitiveAndUngoverned: itemsSensitiveAndUngoverned,
            RulesTotal: inventory.Rules.Count,
            RulesEnabled: enabledRules.Count,
            RulesEnabledWithoutCollections: enabledRules.Count(r => !r.CollectionIds.Any()),
            Collections: collections);
    }
}
