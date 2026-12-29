using Bit.Services.Pam.Governance.Models;

namespace Bit.Services.Pam.Governance.Logic;

/// <summary>
/// Classifies an item by the collections it sits in. The summary and the gap list both use this, so their counts agree.
/// </summary>
public static class ItemGatingClassifier
{
    /// <summary>
    /// Default user collections count as paths, but an item only in those is not counted.
    /// </summary>
    public static ItemGating Classify(
        GovernedCollections governed, IReadOnlyList<Guid> collectionIds, IReadOnlySet<Guid> sharedCollectionIds)
    {
        if (!collectionIds.Any(sharedCollectionIds.Contains))
        {
            return ItemGating.NotCounted;
        }

        var governedCount = collectionIds.Count(governed.IsGoverned);
        if (governedCount == collectionIds.Count)
        {
            return ItemGating.Gated;
        }

        return governedCount > 0 ? ItemGating.Gapped : ItemGating.Ungated;
    }
}
