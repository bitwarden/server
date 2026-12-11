using Bit.Pam.Models;

namespace Bit.Services.Pam.Governance.Models;

/// <summary>
/// The organization's governance-relevant structure at one moment, as ids only: its collections, its access rules, and
/// which collections each live item sits in.
/// </summary>
/// <param name="AllCollectionIds">Every collection, default user collections included. Requests and leases are read
/// through this set.</param>
/// <param name="SharedCollectionIds">The shared collections: the population the coverage figures count.</param>
/// <param name="Rules">Every rule, enabled or not, with the collections it lists.</param>
/// <param name="CollectionIdsByCipherId">Each live organization item (not in the trash) and its collections, empty for
/// an item in none.</param>
public sealed record GovernanceInventory(
    IReadOnlyCollection<Guid> AllCollectionIds,
    IReadOnlySet<Guid> SharedCollectionIds,
    IReadOnlyCollection<AccessRuleDetails> Rules,
    IReadOnlyDictionary<Guid, IReadOnlyList<Guid>> CollectionIdsByCipherId);
