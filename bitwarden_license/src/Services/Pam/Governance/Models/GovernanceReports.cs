using Bit.Pam.Enums;

namespace Bit.Services.Pam.Governance.Models;

/// <summary>Active leases across the organization.</summary>
public record GovernanceLeaseSummary(int Active, int EndingSoon);

/// <summary>Requests awaiting an answer across the organization.</summary>
public record GovernanceApprovalSummary(int Pending, int Overdue, DateTime? OldestPendingDate);

/// <summary>Rotation configs partitioned by state, with the overdue and never-rotated overlays.</summary>
public record GovernanceRotationSummary(
    int Configs,
    int Active,
    int Rotating,
    int Paused,
    int AwaitingManualRotation,
    int Overdue,
    int NeverRotated);

/// <summary>Rule-change counts in the window; <paramref name="Truncated"/> when the audit read hit its cap.</summary>
public record GovernanceRuleChangeCounts(int Created, int Updated, int Deleted, bool Truncated);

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

public record GovernanceSummary(
    DateTime GeneratedDate,
    DateTime WindowStart,
    DateTime WindowEnd,
    GovernanceCoverage Coverage,
    bool CredentialAccessIncluded,
    int GatingGapCount,
    GovernanceLeaseSummary Leases,
    GovernanceApprovalSummary Approvals,
    GovernanceRotationSummary? Rotation,
    GovernanceRuleChangeCounts? RuleChanges);
