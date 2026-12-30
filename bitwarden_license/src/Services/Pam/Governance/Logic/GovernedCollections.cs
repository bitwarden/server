using Bit.Pam.Models;

namespace Bit.Services.Pam.Governance.Logic;

/// <summary>
/// Which collections the access rules gate. A collection is governed when an enabled rule lists it; a rule that is
/// switched off enforces nothing, so a collection it alone lists is ungoverned.
/// </summary>
public sealed class GovernedCollections
{
    private readonly Dictionary<Guid, Guid> _ruleIdByCollection = [];

    public GovernedCollections(IEnumerable<AccessRuleDetails> rules)
    {
        foreach (var rule in rules.Where(r => r.Enabled))
        {
            foreach (var collectionId in rule.CollectionIds)
            {
                _ruleIdByCollection[collectionId] = rule.Id;
            }
        }
    }

    public bool IsGoverned(Guid collectionId) => _ruleIdByCollection.ContainsKey(collectionId);

    /// <summary>The enabled rule governing the collection, or null. A collection links to at most one rule.</summary>
    public Guid? GoverningRuleId(Guid collectionId) =>
        _ruleIdByCollection.TryGetValue(collectionId, out var ruleId) ? ruleId : null;
}
