using Bit.Pam.Enums;
using Bit.Pam.Models;
using Bit.Services.Pam.Governance.Models;

namespace Bit.Services.Pam.Governance.Logic;

/// <summary>
/// Buckets access requests into UTC days. Lease extensions are requests too, but they are applied automatically and are
/// not access requests in the sense a chart means, so they are skipped.
/// </summary>
/// <remarks>
/// Each column dates the moment the thing happened: requested at submission, approved at the approving decision,
/// denied and canceled at the recorded action, expired at the instant the requested window closed. A request approved
/// and then retracted before activation therefore appears in both approved and denied, on the days each occurred.
/// Ending a running lease records a Deny decision against its request but is not a request denial, and is not counted.
/// </remarks>
public static class GovernanceActivityCalculator
{
    public static IReadOnlyList<GovernanceActivityPoint> Build(
        IEnumerable<AccessRequestDetails> requests, DateOnly firstDay, DateOnly lastDay)
    {
        var days = new List<DateOnly>();
        for (var day = firstDay; day <= lastDay; day = day.AddDays(1))
        {
            days.Add(day);
        }

        var requested = days.ToDictionary(d => d, _ => 0);
        var approved = days.ToDictionary(d => d, _ => 0);
        var denied = days.ToDictionary(d => d, _ => 0);
        var expired = days.ToDictionary(d => d, _ => 0);
        var canceled = days.ToDictionary(d => d, _ => 0);

        static void Count(Dictionary<DateOnly, int> series, DateTime? instant)
        {
            if (instant is { } value && series.ContainsKey(DayOf(value)))
            {
                series[DayOf(value)]++;
            }
        }

        foreach (var request in requests.Where(r => r.ExtensionOfLeaseId is null))
        {
            Count(requested, request.CreationDate);

            var approval = request.Decisions
                .Where(d => d.Verdict == AccessDecisionVerdict.Approve)
                .OrderBy(d => d.DecidedAt)
                .FirstOrDefault();
            Count(approved, approval?.DecidedAt);

            switch (request.Status)
            {
                case AccessRequestStatus.Denied:
                    Count(denied, request.ActionDate);
                    break;
                case AccessRequestStatus.Cancelled:
                    Count(canceled, request.ActionDate);
                    break;
                case AccessRequestStatus.Expired:
                    Count(expired, request.NotAfter);
                    break;
            }
        }

        return days
            .Select(d => new GovernanceActivityPoint(
                d, requested[d], approved[d], denied[d], expired[d], canceled[d]))
            .ToList();
    }

    /// <summary>The UTC day of a stored timestamp, which Dapper hands back as Unspecified UTC.</summary>
    public static DateOnly DayOf(DateTime instant) =>
        DateOnly.FromDateTime(instant.Kind == DateTimeKind.Local ? instant.ToUniversalTime() : instant);
}
