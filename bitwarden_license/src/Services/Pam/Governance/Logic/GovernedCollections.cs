using Bit.Pam.Models;

namespace Bit.Services.Pam.Governance.Logic;

/// <summary>
/// Which collections the access rules gate. A collection is governed when an enabled rule lists it; a rule that is
/// switched off enforces nothing, so a collection it alone lists is ungoverned.
/// </summary>
public sealed class GovernedCollections
{
    private readonly Dictionary<Guid, List<Guid>> _enabledRuleIdsByCollection = [];
    private readonly HashSet<Guid> _disabledCollectionIds = [];

    public GovernedCollections(IEnumerable<AccessRuleDetails> rules)
    {
        foreach (var rule in rules)
        {
            foreach (var collectionId in rule.CollectionIds)
            {
                if (!rule.Enabled)
                {
                    _disabledCollectionIds.Add(collectionId);
                    continue;
                }

                if (!_enabledRuleIdsByCollection.TryGetValue(collectionId, out var ruleIds))
                {
                    _enabledRuleIdsByCollection[collectionId] = ruleIds = [];
                }

                ruleIds.Add(rule.Id);
            }
        }
    }

    public bool IsGoverned(Guid collectionId) => _enabledRuleIdsByCollection.ContainsKey(collectionId);

    /// <summary>Ungoverned, and listed by at least one disabled rule.</summary>
    public bool IsCoveredOnlyByDisabledRule(Guid collectionId) =>
        !IsGoverned(collectionId) && _disabledCollectionIds.Contains(collectionId);

    public IReadOnlyList<Guid> EnabledRuleIds(Guid collectionId) =>
        _enabledRuleIdsByCollection.TryGetValue(collectionId, out var ruleIds) ? ruleIds : [];
}
