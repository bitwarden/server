using Bit.HttpExtensions;
using Bit.Services.Pam.Api.Models.Response;
using Bit.Services.Pam.Governance.Models;

namespace Bit.Services.Pam.Governance.Api.Models.Response;

/// <summary>
/// The organization-wide governance aggregates. Counts only; every identifier-bearing list is on its own route.
/// </summary>
public class GovernanceSummaryResponseModel : ResponseModel
{
    public GovernanceSummaryResponseModel(GovernanceSummary summary)
        : base("governanceSummary")
    {
        ArgumentNullException.ThrowIfNull(summary);

        var coverage = summary.Coverage;
        GeneratedAt = summary.GeneratedDate.AsUtc();
        Window = new GovernanceWindowResponseModel(summary.WindowStart, summary.WindowEnd);
        Collections = new CollectionCountsModel
        {
            Total = coverage.CollectionsTotal,
            Governed = coverage.CollectionsGoverned,
            Ungoverned = coverage.CollectionsTotal - coverage.CollectionsGoverned,
            CoveredOnlyByDisabledRule = coverage.CollectionsCoveredOnlyByDisabledRule,
        };
        Items = new ItemCountsModel
        {
            Total = coverage.ItemsTotal,
            Governed = coverage.ItemsGoverned,
            Ungoverned = coverage.ItemsTotal - coverage.ItemsGoverned,
            Sensitive = coverage.ItemsSensitive,
            SensitiveAndUngoverned = coverage.ItemsSensitiveAndUngoverned,
            CredentialAccessIncluded = summary.CredentialAccessIncluded,
        };
        Rules = new RuleCountsModel
        {
            Total = coverage.RulesTotal,
            Enabled = coverage.RulesEnabled,
            Disabled = coverage.RulesTotal - coverage.RulesEnabled,
            EnabledWithoutCollections = coverage.RulesEnabledWithoutCollections,
        };
        GatingGaps = new GatingGapCountModel { Count = summary.GatingGapCount };
        Leases = new LeaseCountsModel
        {
            Active = summary.Leases.Active,
            EndingSoon = summary.Leases.EndingSoon,
            EndingSoonThresholdSeconds = (int)GovernanceThresholds.EndingSoon.TotalSeconds,
        };
        Approvals = new ApprovalCountsModel
        {
            Pending = summary.Approvals.Pending,
            Overdue = summary.Approvals.Overdue,
            OldestPendingAt = summary.Approvals.OldestPendingDate.AsUtc(),
            OverdueAfterSeconds = (int)GovernanceThresholds.OverduePending.TotalSeconds,
        };
        Rotation = summary.Rotation is { } rotation
            ? new RotationCountsModel
            {
                Configs = rotation.Configs,
                Active = rotation.Active,
                Rotating = rotation.Rotating,
                Paused = rotation.Paused,
                AwaitingManualRotation = rotation.AwaitingManualRotation,
                Overdue = rotation.Overdue,
                NeverRotated = rotation.NeverRotated,
            }
            : null;
        RuleChanges = summary.RuleChanges is { } changes
            ? new RuleChangeCountsModel
            {
                Created = changes.Created,
                Updated = changes.Updated,
                Deleted = changes.Deleted,
                Truncated = changes.Truncated,
            }
            : null;
    }

    public DateTime GeneratedAt { get; }

    /// <summary>The range the sensitivity and rule-change figures cover.</summary>
    public GovernanceWindowResponseModel Window { get; }

    public CollectionCountsModel Collections { get; }
    public ItemCountsModel Items { get; }
    public RuleCountsModel Rules { get; }
    public GatingGapCountModel GatingGaps { get; }
    public LeaseCountsModel Leases { get; }
    public ApprovalCountsModel Approvals { get; }

    /// <summary>Null when the organization is not entitled to credential rotation.</summary>
    public RotationCountsModel? Rotation { get; }

    /// <summary>Null while the SQL audit kill switch is on, since the figures are read from the audit trail.</summary>
    public RuleChangeCountsModel? RuleChanges { get; }

    public class CollectionCountsModel
    {
        /// <summary>Shared collections; default user collections are not counted.</summary>
        public int Total { get; init; }

        /// <summary>Listed by an enabled rule.</summary>
        public int Governed { get; init; }

        public int Ungoverned { get; init; }

        /// <summary>A subset of <see cref="Ungoverned"/>: listed by a disabled rule and no enabled one.</summary>
        public int CoveredOnlyByDisabledRule { get; init; }
    }

    public class ItemCountsModel
    {
        /// <summary>Live (not trashed) organization items, in a collection or not.</summary>
        public int Total { get; init; }

        /// <summary>In at least one governed collection. Includes items that also have a gating gap.</summary>
        public int Governed { get; init; }

        public int Ungoverned { get; init; }

        /// <summary>Has a rotation configuration, or a credential-accessed event in the window.</summary>
        public int Sensitive { get; init; }

        public int SensitiveAndUngoverned { get; init; }

        /// <summary>
        /// False when the credential-access half of sensitivity could not be read in full (audit kill switch on, or
        /// more events than one read returns), so <see cref="Sensitive"/> is understated.
        /// </summary>
        public bool CredentialAccessIncluded { get; init; }
    }

    public class RuleCountsModel
    {
        public int Total { get; init; }
        public int Enabled { get; init; }
        public int Disabled { get; init; }
        public int EnabledWithoutCollections { get; init; }
    }

    public class GatingGapCountModel
    {
        /// <summary>Items gated in one collection but reachable ungated through another.</summary>
        public int Count { get; init; }
    }

    public class LeaseCountsModel
    {
        public int Active { get; init; }

        /// <summary>Active leases with no more than <see cref="EndingSoonThresholdSeconds"/> left.</summary>
        public int EndingSoon { get; init; }

        public int EndingSoonThresholdSeconds { get; init; }
    }

    public class ApprovalCountsModel
    {
        /// <summary>Requests with no answer whose requested window is still open.</summary>
        public int Pending { get; init; }

        /// <summary>Pending requests submitted at least <see cref="OverdueAfterSeconds"/> ago.</summary>
        public int Overdue { get; init; }

        public DateTime? OldestPendingAt { get; init; }

        public int OverdueAfterSeconds { get; init; }
    }

    public class RotationCountsModel
    {
        /// <summary>Every rotation config; the four states below partition it.</summary>
        public int Configs { get; init; }

        public int Active { get; init; }
        public int Rotating { get; init; }
        public int Paused { get; init; }
        public int AwaitingManualRotation { get; init; }

        /// <summary>Overlay: neither paused nor rotating, and past its next rotation date.</summary>
        public int Overdue { get; init; }

        /// <summary>Overlay: no successful rotation yet.</summary>
        public int NeverRotated { get; init; }
    }

    public class RuleChangeCountsModel
    {
        public int Created { get; init; }
        public int Updated { get; init; }
        public int Deleted { get; init; }

        /// <summary>True when the audit read hit its cap, so older changes in the window are missing.</summary>
        public bool Truncated { get; init; }
    }
}
