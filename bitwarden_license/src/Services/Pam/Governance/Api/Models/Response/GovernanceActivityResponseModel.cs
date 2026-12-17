using Bit.HttpExtensions;
using Bit.Services.Pam.Governance.Models;

namespace Bit.Services.Pam.Governance.Api.Models.Response;

/// <summary>The activity time series: one point per UTC day, zero-filled.</summary>
public class GovernanceActivityResponseModel : ResponseModel
{
    public GovernanceActivityResponseModel(GovernanceActivity activity)
        : base("governanceActivity")
    {
        ArgumentNullException.ThrowIfNull(activity);

        Window = new GovernanceWindowResponseModel(activity.Start, activity.End);
        Data = activity.Points.Select(p => new GovernanceActivityPointResponseModel(p)).ToList();
        Truncated = activity.Truncated;
    }

    public string Bucket => "day";

    public GovernanceWindowResponseModel Window { get; }

    public IEnumerable<GovernanceActivityPointResponseModel> Data { get; }

    /// <summary>
    /// True when the organization's retained request history was longer than one read walks, so the series may
    /// undercount the oldest days in the window.
    /// </summary>
    public bool Truncated { get; }
}

public class GovernanceActivityPointResponseModel
{
    public GovernanceActivityPointResponseModel(GovernanceActivityPoint point)
    {
        Date = point.Date;
        Requested = point.Requested;
        Approved = point.Approved;
        Denied = point.Denied;
        Expired = point.Expired;
        Canceled = point.Canceled;
    }

    /// <summary>The UTC day, as <c>yyyy-MM-dd</c>.</summary>
    public DateOnly Date { get; }

    /// <summary>Access requests submitted that day.</summary>
    public int Requested { get; }

    /// <summary>Requests approved that day, by an approver or automatically.</summary>
    public int Approved { get; }

    /// <summary>Requests denied, or retracted by an approver before activation, that day.</summary>
    public int Denied { get; }

    /// <summary>Requests whose requested window closed that day without the request being used or answered.</summary>
    public int Expired { get; }

    /// <summary>Requests withdrawn by their requester that day.</summary>
    public int Canceled { get; }
}
