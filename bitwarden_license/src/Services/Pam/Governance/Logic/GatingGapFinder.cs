using Bit.Services.Pam.Governance.Models;

namespace Bit.Services.Pam.Governance.Logic;

/// <summary>
/// Finds the items that are gated in one collection but reachable ungated through another.
/// </summary>
/// <remarks>
/// <para>
/// An item is a gating gap when it is a live organization item in at least one shared collection, with at least one of
/// its collections governed by an enabled rule and at least one governed by none. This is the same "every path must
/// gate" view the lease engine takes (<c>GoverningRuleResolver</c>): any ungated path means nothing governs the item
/// for the member who reaches it.
/// </para>
/// <para>
/// Items in the trash are excluded; they are not in the inventory. Personal items are never in a collection. Archiving
/// is a per-member view and does not change who reaches the item, so archived items are included. Every collection
/// counts as a path, default user collections included, because the engine does not distinguish them, but an item only
/// in default user collections is left out, as in the summary. A collection listed only by a disabled rule is ungated.
/// </para>
/// </remarks>
public static class GatingGapFinder
{
    /// <summary>The gaps, ordered by item id so the result is deterministic.</summary>
    public static IReadOnlyList<GatingGap> Find(GovernanceInventory inventory)
    {
        var governed = new GovernedCollections(inventory.Rules);
        var gaps = new List<GatingGap>();

        foreach (var (cipherId, collectionIds) in inventory.CollectionIdsByCipherId)
        {
            if (ItemGatingClassifier.Classify(governed, collectionIds, inventory.SharedCollectionIds) != ItemGating.Gapped)
            {
                continue;
            }

            var paths = collectionIds.OrderBy(id => id).ToLookup(governed.IsGoverned);
            var gated = paths[true].ToList();
            var ungated = paths[false].ToList();
            var ruleIds = gated.Select(governed.GoverningRuleId).OfType<Guid>().Distinct().OrderBy(id => id).ToList();
            gaps.Add(new GatingGap(cipherId, gated, ungated, ruleIds));
        }

        return gaps.OrderBy(g => g.CipherId).ToList();
    }
}
