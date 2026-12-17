using Bit.Core.Entities;
using Bit.Core.Exceptions;
using Bit.Core.Repositories;
using Bit.Pam.Enums;
using Bit.Pam.Models;
using Bit.Pam.Repositories;
using Bit.Services.Pam.Governance.Queries;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;
using static Bit.Services.Pam.Test.Governance.GovernanceTestData;

namespace Bit.Services.Pam.Test.Governance.Queries;

[SutProviderCustomize]
public class GetGovernanceActivityQueryTests
{
    private static SutProvider<GetGovernanceActivityQuery> Setup(
        Guid organizationId, AccessRequestDetails[]? pending = null, AccessRequestDetails[]? history = null,
        AccessRequestDetails[]? approved = null)
    {
        // The query counts each request once, by Id, so a fixture that left the Id unset still stands for its own request.
        foreach (var request in (pending ?? []).Concat(approved ?? []).Concat(history ?? []))
        {
            if (request.Id == Guid.Empty)
            {
                request.Id = Guid.NewGuid();
            }
        }

        var sutProvider = new SutProvider<GetGovernanceActivityQuery>().WithFakeTimeProvider().Create();
        sutProvider.GetDependency<FakeTimeProvider>().SetUtcNow(Now);
        sutProvider.GetDependency<ICollectionRepository>().GetManyByOrganizationIdAsync(organizationId)
            .Returns([new Collection { Id = Id(1) }, new Collection { Id = Id(2) }]);
        sutProvider.GetDependency<IAccessRequestRepository>()
            .GetManyInboxPendingByCollectionIdsAsync(Arg.Any<IEnumerable<Guid>>(), Now).Returns(pending ?? []);
        sutProvider.GetDependency<IAccessRequestRepository>()
            .GetManyInboxApprovedByCollectionIdsAsync(Arg.Any<IEnumerable<Guid>>(), Now).Returns(approved ?? []);
        var ended = history ?? [];
        sutProvider.GetDependency<IAccessRequestRepository>()
            .GetHistoryPageAsync(Arg.Any<AccessRequestHistoryFilter>())
            .Returns(call =>
            {
                var filter = call.Arg<AccessRequestHistoryFilter>();
                return new AccessRequestHistoryPage
                {
                    Requests = ended.Skip(filter.Skip).Take(filter.Take).ToList(),
                    Total = ended.Length,
                };
            });
        return sutProvider;
    }

    [Theory, BitAutoData]
    public async Task GetAsync_ZeroFillsADayPerUtcDayInTheDefaultWindow(Guid organizationId)
    {
        var sutProvider = Setup(organizationId);

        var activity = await sutProvider.Sut.GetAsync(organizationId, null, null);

        // 30 days back through today, inclusive.
        Assert.Equal(31, activity.Points.Count);
        Assert.Equal(new DateOnly(2026, 11, 3), activity.Points[^1].Date);
        Assert.Equal(new DateOnly(2026, 10, 4), activity.Points[0].Date);
        Assert.All(activity.Points, p => Assert.Equal(0, p.Requested));
    }

    [Theory, BitAutoData]
    public async Task GetAsync_CountsPendingAndHistoricRequestsTogether(Guid organizationId)
    {
        var sutProvider = Setup(organizationId,
            pending: [new AccessRequestDetails { CreationDate = Now.AddHours(-1), Status = AccessRequestStatus.Pending }],
            history:
            [
                new AccessRequestDetails { CreationDate = Now.AddHours(-2), Status = AccessRequestStatus.Cancelled, ActionDate = Now.AddHours(-1) },
                new AccessRequestDetails { CreationDate = Now.AddDays(-1), Status = AccessRequestStatus.Denied, ActionDate = Now.AddDays(-1) },
            ]);

        var activity = await sutProvider.Sut.GetAsync(organizationId, null, null);

        var today = activity.Points[^1];
        var yesterday = activity.Points[^2];
        Assert.Equal(2, today.Requested);
        Assert.Equal(1, today.Canceled);
        Assert.Equal(1, yesterday.Requested);
        Assert.Equal(1, yesterday.Denied);
    }

    [Theory, BitAutoData]
    public async Task GetAsync_ARequestInBothTheApprovedInboxAndTheHistory_IsCountedOnce(Guid organizationId)
    {
        // A lease revoked early leaves its request approved with a window still open, so both reads return it.
        var revoked = new AccessRequestDetails
        {
            Id = Id(9),
            CreationDate = Now.AddHours(-3),
            Status = AccessRequestStatus.Approved,
            ActionDate = Now.AddHours(-2),
            Decisions = [new AccessRequestDecision { Verdict = AccessDecisionVerdict.Approve, DecidedAt = Now.AddHours(-2) }],
        };
        var sutProvider = Setup(organizationId, approved: [revoked], history: [revoked]);

        var activity = await sutProvider.Sut.GetAsync(organizationId, null, null);

        var today = activity.Points[^1];
        Assert.Equal(1, today.Requested);
        Assert.Equal(1, today.Approved);
    }

    [Theory, BitAutoData]
    public async Task GetAsync_ReadsRequestsThroughTheOrganizationsCollections_FromTheRetentionFloor(Guid organizationId)
    {
        var sutProvider = Setup(organizationId);

        await sutProvider.Sut.GetAsync(organizationId, null, null);

        var floorDay = Now.AddDays(-90).Date;
        await sutProvider.GetDependency<IAccessRequestRepository>().Received(1)
            .GetHistoryPageAsync(Arg.Is<AccessRequestHistoryFilter>(f =>
                f.ManageableCollectionIds.Count == 2 && f.Since == floorDay && f.Now == Now &&
                f.UserId == Guid.Empty && f.Skip == 0));
    }

    [Theory, BitAutoData]
    public async Task GetAsync_ReadsEveryHistoryPage(Guid organizationId)
    {
        var history = Enumerable.Range(0, 1200)
            .Select(_ => new AccessRequestDetails { CreationDate = Now.AddHours(-1), Status = AccessRequestStatus.Denied, ActionDate = Now.AddHours(-1) })
            .ToArray();
        var sutProvider = Setup(organizationId, history: history);

        var activity = await sutProvider.Sut.GetAsync(organizationId, null, null);

        Assert.Equal(1200, activity.Points[^1].Requested);
        Assert.False(activity.Truncated);
    }

    [Theory, BitAutoData]
    public async Task GetAsync_AHistoryExactlyAsLongAsTheCap_IsNotTruncated(Guid organizationId)
    {
        var sutProvider = Setup(organizationId, history: History(500 * GetGovernanceActivityQuery.MaxHistoryPages));

        var activity = await sutProvider.Sut.GetAsync(organizationId, null, null);

        Assert.Equal(500 * GetGovernanceActivityQuery.MaxHistoryPages, activity.Points[^1].Requested);
        Assert.False(activity.Truncated);
    }

    [Theory, BitAutoData]
    public async Task GetAsync_AHistoryLongerThanTheCap_StopsAtTheCapAndReportsTruncation(Guid organizationId)
    {
        var sutProvider = Setup(organizationId, history: History(500 * GetGovernanceActivityQuery.MaxHistoryPages + 1));

        var activity = await sutProvider.Sut.GetAsync(organizationId, null, null);

        Assert.Equal(500 * GetGovernanceActivityQuery.MaxHistoryPages, activity.Points[^1].Requested);
        Assert.True(activity.Truncated);
        await sutProvider.GetDependency<IAccessRequestRepository>()
            .Received(GetGovernanceActivityQuery.MaxHistoryPages)
            .GetHistoryPageAsync(Arg.Any<AccessRequestHistoryFilter>());
    }

    private static AccessRequestDetails[] History(int count) => Enumerable.Range(0, count)
        .Select(_ => new AccessRequestDetails { CreationDate = Now.AddHours(-1), Status = AccessRequestStatus.Denied, ActionDate = Now.AddHours(-1) })
        .ToArray();

    [Theory, BitAutoData]
    public async Task GetAsync_CountsApprovedRequestsStillLive(Guid organizationId)
    {
        var sutProvider = Setup(organizationId);
        sutProvider.GetDependency<IAccessRequestRepository>()
            .GetManyInboxApprovedByCollectionIdsAsync(Arg.Any<IEnumerable<Guid>>(), Now)
            .Returns([new AccessRequestDetails { CreationDate = Now.AddHours(-3), Status = AccessRequestStatus.Approved, ActionDate = Now.AddHours(-2) }]);

        var activity = await sutProvider.Sut.GetAsync(organizationId, null, null);

        Assert.Equal(1, activity.Points[^1].Requested);
    }

    [Theory, BitAutoData]
    public async Task GetAsync_ExplicitRange_BoundsTheSeries(Guid organizationId)
    {
        var sutProvider = Setup(organizationId);

        var activity = await sutProvider.Sut.GetAsync(organizationId, Now.AddDays(-2), Now.AddDays(-1));

        Assert.Equal(2, activity.Points.Count);
        Assert.Equal(new DateOnly(2026, 11, 1), activity.Points[0].Date);
    }

    [Theory, BitAutoData]
    public async Task GetAsync_AnAbsurdRange_IsRejected(Guid organizationId)
    {
        var sutProvider = Setup(organizationId);

        await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.GetAsync(organizationId, Now.AddYears(-3), Now));

        await sutProvider.GetDependency<IAccessRequestRepository>().DidNotReceiveWithAnyArgs()
            .GetManyInboxPendingByCollectionIdsAsync(default!, default);
    }

    [Theory, BitAutoData]
    public async Task GetAsync_AnEmptyOrganization_StillReturnsTheZeroSeries(Guid organizationId)
    {
        var sutProvider = Setup(organizationId);
        sutProvider.GetDependency<ICollectionRepository>().GetManyByOrganizationIdAsync(organizationId).Returns([]);

        var activity = await sutProvider.Sut.GetAsync(organizationId, Now.AddDays(-1), Now);

        Assert.Equal(2, activity.Points.Count);
    }
}
