using Bit.Pam.Enums;
using Bit.Pam.Models;
using Bit.Services.Pam.Governance.Logic;
using Xunit;

namespace Bit.Services.Pam.Test.Governance.Logic;

public class GovernanceActivityCalculatorTests
{
    private static readonly DateOnly _day1 = new(2026, 11, 1);
    private static readonly DateOnly _day3 = new(2026, 11, 3);

    private static DateTime At(int day, int hour = 12) => new(2026, 11, day, hour, 0, 0, DateTimeKind.Utc);

    private static AccessRequestDetails Request(
        DateTime created, AccessRequestStatus status, DateTime? actionDate = null, DateTime? notAfter = null,
        Guid? extensionOf = null, params AccessRequestDecision[] decisions) => new()
        {
            Id = Guid.NewGuid(),
            CreationDate = created,
            Status = status,
            ActionDate = actionDate,
            NotAfter = notAfter ?? created.AddHours(1),
            ExtensionOfLeaseId = extensionOf,
            Decisions = [.. decisions],
        };

    private static AccessRequestDecision Decision(AccessDecisionVerdict verdict, DateTime at) =>
        new() { Verdict = verdict, DecidedAt = at };

    [Fact]
    public void Build_ZeroFillsEveryDayInTheRange()
    {
        var points = GovernanceActivityCalculator.Build([], _day1, _day3);

        Assert.Equal([_day1, _day1.AddDays(1), _day3], points.Select(p => p.Date));
        Assert.All(points, p => Assert.Equal(0, p.Requested + p.Approved + p.Denied + p.Expired + p.Canceled));
    }

    [Fact]
    public void Build_DatesEachColumnAtTheMomentItHappened()
    {
        var requests = new[]
        {
            // Submitted day 1, approved day 2, then retracted day 3 before activation.
            Request(At(1), AccessRequestStatus.Denied, actionDate: At(3),
                decisions: [Decision(AccessDecisionVerdict.Approve, At(2)), Decision(AccessDecisionVerdict.Deny, At(3))]),
            Request(At(2), AccessRequestStatus.Cancelled, actionDate: At(2, 18)),
            Request(At(1), AccessRequestStatus.Expired, notAfter: At(3, 1)),
        };

        var points = GovernanceActivityCalculator.Build(requests, _day1, _day3).ToDictionary(p => p.Date);

        Assert.Equal(2, points[_day1].Requested);
        Assert.Equal(1, points[_day1.AddDays(1)].Requested);
        Assert.Equal(1, points[_day1.AddDays(1)].Approved);
        Assert.Equal(1, points[_day1.AddDays(1)].Canceled);
        Assert.Equal(1, points[_day3].Denied);
        Assert.Equal(1, points[_day3].Expired);
    }

    [Fact]
    public void Build_AnAutoApprovalCountsAsApproved()
    {
        var request = Request(At(1), AccessRequestStatus.Approved,
            decisions: [new AccessRequestDecision
            {
                DeciderKind = AccessDeciderKind.Automatic,
                Verdict = AccessDecisionVerdict.Approve,
                DecidedAt = At(1),
            }]);

        var point = GovernanceActivityCalculator.Build([request], _day1, _day1).Single();

        Assert.Equal(1, point.Approved);
    }

    [Fact]
    public void Build_EndingARunningLease_IsNotARequestDenial()
    {
        // Revoking a lease records a Deny decision on the request but leaves the request approved.
        var request = Request(At(1), AccessRequestStatus.Approved, decisions:
            [Decision(AccessDecisionVerdict.Approve, At(1)), Decision(AccessDecisionVerdict.Deny, At(1, 20))]);

        var point = GovernanceActivityCalculator.Build([request], _day1, _day1).Single();

        Assert.Equal(0, point.Denied);
        Assert.Equal(1, point.Approved);
    }

    [Fact]
    public void Build_LeaseExtensionsAreNotCounted()
    {
        var extension = Request(At(1), AccessRequestStatus.Approved, extensionOf: Guid.NewGuid(),
            decisions: [Decision(AccessDecisionVerdict.Approve, At(1))]);

        var point = GovernanceActivityCalculator.Build([extension], _day1, _day1).Single();

        Assert.Equal(0, point.Requested + point.Approved);
    }

    [Fact]
    public void Build_EventsOutsideTheRangeAreIgnored()
    {
        var request = Request(At(1).AddDays(-5), AccessRequestStatus.Pending);

        var point = GovernanceActivityCalculator.Build([request], _day1, _day1).Single();

        Assert.Equal(0, point.Requested);
    }

    [Fact]
    public void Build_BucketsByUtcDay_IncludingUnspecifiedKinds()
    {
        // Dapper returns Unspecified timestamps; they are UTC.
        var created = new DateTime(2026, 11, 1, 23, 59, 59, DateTimeKind.Unspecified);

        var points = GovernanceActivityCalculator.Build(
            [Request(created, AccessRequestStatus.Pending)], _day1, _day1.AddDays(1));

        Assert.Equal(1, points[0].Requested);
        Assert.Equal(0, points[1].Requested);
    }

    [Fact]
    public void DayOf_ConvertsLocalTimeToUtc()
    {
        var local = new DateTime(2026, 11, 1, 23, 0, 0, DateTimeKind.Utc).ToLocalTime();

        Assert.Equal(_day1, GovernanceActivityCalculator.DayOf(local));
    }
}
