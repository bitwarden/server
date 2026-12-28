namespace Bit.Services.Pam.Governance.Models;

/// <summary>An item gated through one collection but reachable ungated through another.</summary>
/// <param name="GatingRuleIds">The distinct rules governing the gated collections. A collection has at most one rule, so
/// there is more than one id only when the gated collections belong to different rules.</param>
public sealed record GatingGap(
    Guid CipherId,
    IReadOnlyList<Guid> GatedCollectionIds,
    IReadOnlyList<Guid> UngatedCollectionIds,
    IReadOnlyList<Guid> GatingRuleIds);
