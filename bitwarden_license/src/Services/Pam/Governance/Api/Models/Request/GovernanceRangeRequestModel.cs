using Bit.Services.Pam.Api.Models.Request;

namespace Bit.Services.Pam.Governance.Api.Models.Request;

/// <summary>The range a governance read covers, as query parameters.</summary>
public class GovernanceRangeRequestModel
{
    /// <summary>
    /// Inclusive lower bound. Absent reaches back 30 days from <see cref="End"/>. A range wider than the 90-day audit
    /// retention window is rejected.
    /// </summary>
    public DateTime? Start { get; set; }

    /// <summary>Inclusive upper bound. Absent, or later than now, is now.</summary>
    public DateTime? End { get; set; }

    public (DateTime? Start, DateTime? End) ToRange() => (Start.ToUtc(), End.ToUtc());
}
