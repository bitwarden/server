using Bit.HttpExtensions;
using Bit.Services.Pam.Governance.Models;

namespace Bit.Services.Pam.Governance.Api.Models.Response;

/// <summary>An item gated through one collection but reachable ungated through another. Ids only.</summary>
public class GovernanceGatingGapResponseModel : ResponseModel
{
    public GovernanceGatingGapResponseModel(GatingGap gap)
        : base("governanceGatingGap")
    {
        ArgumentNullException.ThrowIfNull(gap);

        CipherId = gap.CipherId;
        GatedCollectionIds = gap.GatedCollectionIds.ToList();
        UngatedCollectionIds = gap.UngatedCollectionIds.ToList();
        GatingRuleIds = gap.GatingRuleIds.ToList();
    }

    public Guid CipherId { get; }

    /// <summary>The item's collections that an enabled rule governs.</summary>
    public IEnumerable<Guid> GatedCollectionIds { get; }

    /// <summary>The item's collections that no enabled rule governs; the routes around the gate.</summary>
    public IEnumerable<Guid> UngatedCollectionIds { get; }

    /// <summary>The enabled rules governing <see cref="GatedCollectionIds"/>.</summary>
    public IEnumerable<Guid> GatingRuleIds { get; }
}
