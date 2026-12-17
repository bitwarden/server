namespace Bit.Services.Pam.Governance.Models;

/// <summary>The fixed cut-offs the governance figures are derived with. Echoed in the responses so clients need not
/// hard-code them.</summary>
public static class GovernanceThresholds
{
    /// <summary>A live lease with no more than this left is ending soon; the client's
    /// <c>ENDING_SOON_THRESHOLD_MS</c>.</summary>
    public static readonly TimeSpan EndingSoon = TimeSpan.FromMinutes(5);

    /// <summary>An answerable request unanswered for at least this long since submission is overdue.</summary>
    public static readonly TimeSpan OverduePending = TimeSpan.FromHours(24);
}
