using Bit.Pam.Models;

namespace Bit.Services.Pam.Governance.Logic;

/// <summary>
/// Which collections the access rules gate. A collection is governed when an enabled rule lists it; a rule that is
/// switched off enforces nothing, so a collection it alone lists is ungoverned.
/// </summary>
public sealed class GovernedCollections
{
    private readonly Dictionary<Guid, List<Guid>> _enabledRuleIdsByCollection = [];

    public GovernedCollections(IEnumerable<AccessRuleDetails> rules)
    {
        foreach (var rule in rules.Where(r => r.Enabled))
        {
            foreach (var collectionId in rule.CollectionIds)
            {
                if (!_enabledRuleIdsByCollection.TryGetValue(collectionId, out var ruleIds))
                {
                    _enabledRuleIdsByCollection[collectionId] = ruleIds = [];
                }

                ruleIds.Add(rule.Id);
            }
        }
    }

    public bool IsGoverned(Guid collectionId) => _enabledRuleIdsByCollection.ContainsKey(collectionId);

    /// <summary>The enabled rules listing the collection; empty for an ungoverned one.</summary>
    public IReadOnlyList<Guid> EnabledRuleIds(Guid collectionId) =>
        _enabledRuleIdsByCollection.TryGetValue(collectionId, out var ruleIds) ? ruleIds : [];
}
