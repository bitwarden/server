using Bit.Services.Pam.Api.Models.Request;

namespace Bit.Services.Pam.Governance.Api.Models.Request;

/// <summary>Query parameters of the rule-change list.</summary>
public class GovernanceRuleChangesRequestModel : GovernancePageRequestModel
{
    /// <summary>Inclusive lower bound. Absent is 30 days before <see cref="End"/>.</summary>
    public DateTime? Start { get; set; }

    /// <summary>Inclusive upper bound. Absent is now.</summary>
    public DateTime? End { get; set; }

    public (DateTime? Start, DateTime? End) ToRange() => (Start.ToUtc(), End.ToUtc());
}
