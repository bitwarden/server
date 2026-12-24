using Bit.Services.Pam.Governance.Models;

namespace Bit.Services.Pam.Governance.Logic;

/// <summary>
/// The coverage figures, as a pure function of the inventory.
/// </summary>
/// <remarks>
/// Items follow the same "every path must gate" view the lease engine takes (<c>GoverningRuleResolver</c>): an item is
/// gated only when every collection it sits in, default user collections included, is governed by an enabled rule.
/// An item with any ungated path is ungated, and one that also has a gated path is gapped, since members of the
/// ungated collection reach it with no request. Shared collections are counted on their own, without default user
/// collections, so the total does not grow with headcount.
/// </remarks>
public static class GovernanceCoverageCalculator
{
    public static GovernanceCoverage Calculate(GovernanceInventory inventory)
    {
        var governed = new GovernedCollections(inventory.Rules);

        var itemsTotal = 0;
        var itemsGated = 0;
        var itemsGapped = 0;
        foreach (var collectionIds in inventory.CollectionIdsByCipherId.Values)
        {
            if (collectionIds.Count == 0)
            {
                continue;
            }

            itemsTotal++;
            var gatedPaths = collectionIds.Count(governed.IsGoverned);
            if (gatedPaths == collectionIds.Count)
            {
                itemsGated++;
            }
            else if (gatedPaths > 0)
            {
                itemsGapped++;
            }
        }

        return new GovernanceCoverage(
            CollectionsTotal: inventory.SharedCollectionIds.Count,
            CollectionsGated: inventory.SharedCollectionIds.Count(governed.IsGoverned),
            ItemsTotal: itemsTotal,
            ItemsGated: itemsGated,
            ItemsGapped: itemsGapped,
            RulesEnabled: inventory.Rules.Count(r => r.Enabled));
    }
}
