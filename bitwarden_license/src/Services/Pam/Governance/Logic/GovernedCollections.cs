using Bit.Pam.Models;

namespace Bit.Services.Pam.Governance.Logic;

/// <summary>
/// Which collections the access rules gate. A collection is governed when an enabled rule lists it; a rule that is
/// switched off enforces nothing, so a collection it alone lists is ungoverned.
/// </summary>
public sealed class GovernedCollections
{
    private readonly HashSet<Guid> _governedCollectionIds;

    public GovernedCollections(IEnumerable<AccessRuleDetails> rules)
    {
        _governedCollectionIds = rules
            .Where(r => r.Enabled)
            .SelectMany(r => r.CollectionIds)
            .ToHashSet();
    }

    public bool IsGoverned(Guid collectionId) => _governedCollectionIds.Contains(collectionId);
}
