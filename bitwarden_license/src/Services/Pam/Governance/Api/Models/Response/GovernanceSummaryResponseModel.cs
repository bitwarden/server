using Bit.HttpExtensions;
using Bit.Services.Pam.Governance.Models;

namespace Bit.Services.Pam.Governance.Api.Models.Response;

/// <summary>
/// The Coverage page's summary: counts only, never names or other identifiers. "Gated" means governed by at least one
/// enabled access rule.
/// </summary>
public class GovernanceSummaryResponseModel : ResponseModel
{
    public GovernanceSummaryResponseModel(GovernanceCoverage coverage)
        : base("governanceSummary")
    {
        ArgumentNullException.ThrowIfNull(coverage);

        Collections = new GovernanceCollectionCountsModel(
            coverage.CollectionsTotal, coverage.CollectionsGated, coverage.CollectionsUngated);
        Items = new GovernanceItemCountsModel(
            coverage.ItemsTotal, coverage.ItemsGated, coverage.ItemsUngated, coverage.ItemsGapped);
        Rules = new GovernanceRuleCountsModel(coverage.RulesEnabled);
    }

    public GovernanceCollectionCountsModel Collections { get; }
    public GovernanceItemCountsModel Items { get; }
    public GovernanceRuleCountsModel Rules { get; }

    /// <param name="Total">Shared collections; default user collections are not counted.</param>
    /// <param name="Gated">Listed by at least one enabled rule.</param>
    /// <param name="Ungated">Listed by no enabled rule, including collections listed only by disabled rules.</param>
    public record GovernanceCollectionCountsModel(int Total, int Gated, int Ungated);

    /// <param name="Total">Live items in at least one shared collection; items only in default user collections are
    /// not counted.</param>
    /// <param name="Gated">Every collection the item is in is gated.</param>
    /// <param name="Ungated">In at least one ungated collection.</param>
    /// <param name="Gapped">In at least one gated and at least one ungated collection; a subset of
    /// <paramref name="Ungated"/>.</param>
    public record GovernanceItemCountsModel(int Total, int Gated, int Ungated, int Gapped);

    /// <param name="Enabled">Enabled rules. Zero means nothing is gated, whether no rule exists or every rule is
    /// disabled.</param>
    public record GovernanceRuleCountsModel(int Enabled);
}
