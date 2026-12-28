namespace Bit.Services.Pam.Governance.Models;

/// <summary>
/// The organization's coverage figures, computed from one <see cref="GovernanceInventory"/>. "Gated" means governed by
/// at least one enabled access rule.
/// </summary>
/// <param name="CollectionsTotal">Shared collections; default user collections are not counted.</param>
/// <param name="CollectionsGated">Shared collections listed by at least one enabled rule.</param>
/// <param name="ItemsTotal">Live items in at least one shared collection. Items only in default user collections, or
/// in none, are not counted.</param>
/// <param name="ItemsGated">Items whose every collection is gated.</param>
/// <param name="ItemsGapped">Items in at least one gated and at least one ungated collection; a subset of
/// <see cref="ItemsUngated"/>.</param>
/// <param name="RulesEnabled">Enabled rules. Zero means nothing is gated, whether no rule exists or every rule is
/// disabled.</param>
public record GovernanceCoverage(
    int CollectionsTotal,
    int CollectionsGated,
    int ItemsTotal,
    int ItemsGated,
    int ItemsGapped,
    int RulesEnabled)
{
    /// <summary>Shared collections with no enabled rule, including those listed only by disabled rules.</summary>
    public int CollectionsUngated => CollectionsTotal - CollectionsGated;

    /// <summary>Items in at least one ungated collection: the gapped items and those in ungated collections only.</summary>
    public int ItemsUngated => ItemsTotal - ItemsGated;
}
