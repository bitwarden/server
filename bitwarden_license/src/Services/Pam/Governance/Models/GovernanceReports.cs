using Bit.Pam.Enums;

namespace Bit.Services.Pam.Governance.Models;

public record GovernanceRuleChange(Guid RuleId, AccessAuditEventKind Kind, DateTime OccurredDate);

public record GovernanceRuleChanges(IReadOnlyList<GovernanceRuleChange> All, bool Truncated);

/// <summary>One UTC day of the activity series.</summary>
public record GovernanceActivityPoint(DateOnly Date, int Requested, int Approved, int Denied, int Expired, int Canceled);

/// <summary>
/// The daily request series for a window. <paramref name="Truncated"/> is set when the retained request history was
/// longer than one read walks, so the oldest days may be undercounted.
/// </summary>
public record GovernanceActivity(
    DateTime Start, DateTime End, IReadOnlyList<GovernanceActivityPoint> Points, bool Truncated);
