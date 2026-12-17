using Bit.Services.Pam.Api.Models.Response;

namespace Bit.Services.Pam.Governance.Api.Models.Response;

/// <summary>The resolved range a figure covers.</summary>
public class GovernanceWindowResponseModel
{
    public GovernanceWindowResponseModel(DateTime start, DateTime end)
    {
        Start = start.AsUtc();
        End = end.AsUtc();
    }

    public DateTime Start { get; }
    public DateTime End { get; }
}
