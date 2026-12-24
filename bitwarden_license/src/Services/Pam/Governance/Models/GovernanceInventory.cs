using Bit.Pam.Models;

namespace Bit.Services.Pam.Governance.Models;

/// <summary>
/// The organization's governance-relevant structure at one moment, as ids only: its shared collections, its access
/// rules, and which collections each live item sits in. Every governance figure is a pure function of one inventory.
/// </summary>
/// <param name="SharedCollectionIds">The shared collections; default user collections are not included.</param>
/// <param name="Rules">Every rule, enabled or not, with the collections it lists.</param>
/// <param name="CollectionIdsByCipherId">Each live organization item (not in the trash) and its distinct collections,
/// default user collections included; empty for an item in none.</param>
public sealed record GovernanceInventory(
    IReadOnlySet<Guid> SharedCollectionIds,
    IReadOnlyCollection<AccessRuleDetails> Rules,
    IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> CollectionIdsByCipherId);
