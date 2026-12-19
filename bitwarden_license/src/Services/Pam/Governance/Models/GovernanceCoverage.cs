namespace Bit.Services.Pam.Governance.Models;


/// <summary>An item gated through one collection but reachable ungated through another.</summary>
public record GatingGap(
    Guid CipherId,
    IReadOnlyList<Guid> GatedCollectionIds,
    IReadOnlyList<Guid> UngatedCollectionIds,
    IReadOnlyList<Guid> GatingRuleIds);
