using Bit.Core.Repositories;
using Bit.Pam.Models;
using Bit.Pam.Repositories;
using Bit.Services.Pam.Governance.Logic;
using Bit.Services.Pam.Governance.Models;
using Bit.Services.Pam.Governance.Queries.Interfaces;
using Bit.Services.Pam.OrganizationFeatures.Queries;

namespace Bit.Services.Pam.Governance.Queries;

/// <summary>
/// Derives the activity series from the request and decision rows rather than the audit trail. The rows are the state
/// the dashboard's other figures describe and are unaffected by the audit kill switch, and the trail records no event
/// when a request lapses unanswered. Ids are read through the organization's collections, so requests whose collection
/// has since been deleted are not counted.
/// </summary>
public class GetGovernanceActivityQuery : IGetGovernanceActivityQuery
{
    private const int HistoryPageSize = 500;

    /// <summary>
    /// How many history pages one read walks, so the read is bounded however much history the organization keeps.
    /// A longer history is reported as truncated rather than read to the end.
    /// </summary>
    public const int MaxHistoryPages = 20;

    private readonly ICollectionRepository _collectionRepository;
    private readonly IAccessRequestRepository _accessRequestRepository;
    private readonly TimeProvider _timeProvider;

    public GetGovernanceActivityQuery(
        ICollectionRepository collectionRepository,
        IAccessRequestRepository accessRequestRepository,
        TimeProvider timeProvider)
    {
        _collectionRepository = collectionRepository;
        _accessRequestRepository = accessRequestRepository;
        _timeProvider = timeProvider;
    }

    public async Task<GovernanceActivity> GetAsync(Guid organizationId, DateTime? start, DateTime? end)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var (windowStart, windowEnd) = GovernanceWindow.Resolve(start, end, now);

        var collectionIds = (await _collectionRepository.GetManyByOrganizationIdAsync(organizationId))
            .Select(c => c.Id)
            .ToList();

        // Open and approved-but-live requests, plus every ended one since the start of the retention day, so a request
        // created before the window and decided inside it is still seen.
        var since = now.AddDays(-AccessHistoryWindow.RetentionDays).Date;
        var pendingTask = _accessRequestRepository.GetManyInboxPendingByCollectionIdsAsync(collectionIds, now);
        var approvedTask = _accessRequestRepository.GetManyInboxApprovedByCollectionIdsAsync(collectionIds, now);
        var endedTask = ReadEndedAsync(collectionIds, since, now);
        await Task.WhenAll(pendingTask, approvedTask, endedTask);

        // The approved inbox holds every approved request whose window is still open, including one whose lease was
        // revoked or cancelled early, and the history read returns that same request as ended. Count each request once.
        var requests = pendingTask.Result
            .Concat(approvedTask.Result)
            .Concat(endedTask.Result.Requests)
            .DistinctBy(r => r.Id)
            .ToList();

        var points = GovernanceActivityCalculator.Build(
            requests,
            GovernanceActivityCalculator.DayOf(windowStart),
            GovernanceActivityCalculator.DayOf(windowEnd));

        return new GovernanceActivity(windowStart, windowEnd, points, endedTask.Result.Truncated);
    }

    private async Task<(List<AccessRequestDetails> Requests, bool Truncated)> ReadEndedAsync(
        IReadOnlyCollection<Guid> collectionIds, DateTime since, DateTime now)
    {
        var ended = new List<AccessRequestDetails>();
        if (collectionIds.Count == 0)
        {
            return (ended, false);
        }

        // The organization's whole history, not a caller's inbox: no user id, so no one's own requests are added.
        for (var pageNumber = 0; pageNumber < MaxHistoryPages; pageNumber++)
        {
            var page = await _accessRequestRepository.GetHistoryPageAsync(new AccessRequestHistoryFilter
            {
                ManageableCollectionIds = collectionIds,
                UserId = Guid.Empty,
                Since = since,
                Now = now,
                Skip = ended.Count,
                Take = HistoryPageSize,
            });
            ended.AddRange(page.Requests);
            if (page.Requests.Count == 0 || ended.Count >= page.Total)
            {
                return (ended, false);
            }
        }

        return (ended, true);
    }
}
