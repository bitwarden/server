using Bit.Services.Pam.Api.Models.Request;

namespace Bit.Services.Pam.Governance.Api.Models.Request;

/// <summary>Query parameters of the collection coverage list.</summary>
public class GovernanceCoverageRequestModel : GovernancePageRequestModel
{
    /// <summary>Inclusive lower bound of the window credential access is read over. Absent is 30 days before
    /// <see cref="End"/>.</summary>
    public DateTime? Start { get; set; }

    /// <summary>Inclusive upper bound of that window. Absent is now.</summary>
    public DateTime? End { get; set; }

    /// <summary>Keep only collections no enabled rule lists. Absent returns every shared collection.</summary>
    public bool? UngovernedOnly { get; set; }

    public (DateTime? Start, DateTime? End) ToRange() => (Start.ToUtc(), End.ToUtc());
}
