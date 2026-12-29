using Bit.Core.Enums;
using Bit.Core.Models.Data;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.Vault.Entities;
using Xunit;
using Event = Bit.Core.Entities.Event;
using IEventRepository = Bit.Core.Repositories.IEventRepository;

namespace Bit.Infrastructure.IntegrationTest.Dirt.Repositories;

/// <summary>
/// Covers reading events page by page when many of them have the same date, which is what bulk actions write.
/// <c>SelfHosted = true</c> resolves to the Dapper implementation on SQL Server and the EF implementation on the
/// other providers.
/// </summary>
public class EventRepositoryPagingTests
{
    private const int _pageSize = 3;
    private const int _bulkActionEventCount = _pageSize * 3 + 1;

    // A fraction of a second that every provider stores without rounding, including SQL Server's DATETIME parameters.
    private static readonly DateTime _bulkActionDate =
        new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc).AddMilliseconds(120);
    private static readonly DateTime _startDate = _bulkActionDate.AddDays(-1);
    private static readonly DateTime _endDate = _bulkActionDate.AddDays(1);

    private readonly Guid _organizationId = Guid.NewGuid();
    private readonly Guid _providerId = Guid.NewGuid();
    private readonly Guid _actingUserId = Guid.NewGuid();
    private readonly Guid _resourceId = Guid.NewGuid();

    [Theory, DatabaseData(SelfHosted = true)]
    public Task GetManyByUserAsync_EventsSharingADate_ReturnsEachOnce(IEventRepository sut) =>
        AssertReadsEachEventOnceAsync(sut,
            () => new Event { ActingUserId = _actingUserId },
            page => sut.GetManyByUserAsync(_actingUserId, _startDate, _endDate, page));

    [Theory, DatabaseData(SelfHosted = true)]
    public Task GetManyByOrganizationAsync_EventsSharingADate_ReturnsEachOnce(IEventRepository sut) =>
        AssertReadsEachEventOnceAsync(sut,
            () => new Event { OrganizationId = _organizationId },
            page => sut.GetManyByOrganizationAsync(_organizationId, _startDate, _endDate, page));

    [Theory, DatabaseData(SelfHosted = true)]
    public Task GetManyByOrganizationActingUserAsync_EventsSharingADate_ReturnsEachOnce(IEventRepository sut) =>
        AssertReadsEachEventOnceAsync(sut,
            () => new Event { OrganizationId = _organizationId, ActingUserId = _actingUserId },
            page => sut.GetManyByOrganizationActingUserAsync(
                _organizationId, _actingUserId, _startDate, _endDate, page));

    [Theory, DatabaseData(SelfHosted = true)]
    public Task GetManyByOrganizationServiceAccountAsync_EventsSharingADate_ReturnsEachOnce(IEventRepository sut) =>
        AssertReadsEachEventOnceAsync(sut,
            () => new Event { OrganizationId = _organizationId, ServiceAccountId = _resourceId },
            page => sut.GetManyByOrganizationServiceAccountAsync(
                _organizationId, _resourceId, _startDate, _endDate, page));

    [Theory, DatabaseData(SelfHosted = true)]
    public Task GetManyByProviderAsync_EventsSharingADate_ReturnsEachOnce(IEventRepository sut) =>
        AssertReadsEachEventOnceAsync(sut,
            () => new Event { ProviderId = _providerId },
            page => sut.GetManyByProviderAsync(_providerId, _startDate, _endDate, page));

    [Theory, DatabaseData(SelfHosted = true)]
    public Task GetManyByProviderActingUserAsync_EventsSharingADate_ReturnsEachOnce(IEventRepository sut) =>
        AssertReadsEachEventOnceAsync(sut,
            () => new Event { ProviderId = _providerId, ActingUserId = _actingUserId },
            page => sut.GetManyByProviderActingUserAsync(_providerId, _actingUserId, _startDate, _endDate, page));

    [Theory, DatabaseData(SelfHosted = true)]
    public Task GetManyByCipherAsync_EventsSharingADate_ReturnsEachOnce(IEventRepository sut) =>
        AssertReadsEachEventOnceAsync(sut,
            () => new Event { OrganizationId = _organizationId, CipherId = _resourceId },
            page => sut.GetManyByCipherAsync(
                new Cipher { Id = _resourceId, OrganizationId = _organizationId }, _startDate, _endDate, page));

    [Theory, DatabaseData(SelfHosted = true)]
    public Task GetManyBySecretAsync_EventsSharingADate_ReturnsEachOnce(IEventRepository sut) =>
        AssertReadsEachEventOnceAsync(sut,
            () => new Event { OrganizationId = _organizationId, SecretId = _resourceId },
            page => sut.GetManyBySecretAsync(
                new Secret { Id = _resourceId, OrganizationId = _organizationId }, _startDate, _endDate, page));

    [Theory, DatabaseData(SelfHosted = true)]
    public Task GetManyByProjectAsync_EventsSharingADate_ReturnsEachOnce(IEventRepository sut) =>
        AssertReadsEachEventOnceAsync(sut,
            () => new Event { OrganizationId = _organizationId, ProjectId = _resourceId },
            page => sut.GetManyByProjectAsync(
                new Project { Id = _resourceId, OrganizationId = _organizationId }, _startDate, _endDate, page));

    [Theory, DatabaseData(SelfHosted = true)]
    public Task GetManyBySendAsync_EventsSharingADate_ReturnsEachOnce(IEventRepository sut) =>
        AssertReadsEachEventOnceAsync(sut,
            () => new Event { OrganizationId = _organizationId, SendId = _resourceId },
            page => sut.GetManyBySendAsync(_organizationId, _resourceId, _startDate, _endDate, page));

    [Theory, DatabaseData(SelfHosted = true)]
    public Task GetManyByOrganizationAsync_EventsSavedInBulk_ReturnsEachOnce(IEventRepository sut) =>
        AssertReadsEachEventOnceAsync(sut,
            () => new Event { OrganizationId = _organizationId },
            page => sut.GetManyByOrganizationAsync(_organizationId, _startDate, _endDate, page),
            save: Save.InBulk);

    [Theory, DatabaseData(SelfHosted = true)]
    public Task GetManyByOrganizationAsync_EventsSavedBothWays_ReturnsEachOnce(IEventRepository sut) =>
        AssertReadsEachEventOnceAsync(sut,
            () => new Event { OrganizationId = _organizationId },
            page => sut.GetManyByOrganizationAsync(_organizationId, _startDate, _endDate, page),
            save: Save.BothWays);

    [Theory, DatabaseData(SelfHosted = true)]
    public Task GetManyByOrganizationAsync_PageEndsOnTheLastEventOfADate_ReturnsEachOnce(IEventRepository sut) =>
        AssertReadsEachEventOnceAsync(sut,
            () => new Event { OrganizationId = _organizationId },
            page => sut.GetManyByOrganizationAsync(_organizationId, _startDate, _endDate, page),
            // The newer single event, then the whole bulk action.
            pageSize: 1 + _bulkActionEventCount);

    [Theory, DatabaseData(SelfHosted = true)]
    public async Task GetManyByOrganizationAsync_PageSizeOfZero_ReturnsNoEvents(IEventRepository sut)
    {
        await CreateEventsAsync(sut, () => new Event { OrganizationId = _organizationId });

        var result = await sut.GetManyByOrganizationAsync(_organizationId, _startDate, _endDate,
            new PageOptions { PageSize = 0 });

        Assert.Empty(result.Data);
    }

    [Theory, DatabaseData(SelfHosted = true)]
    public async Task GetManyByOrganizationAsync_EventAddedBetweenPages_DoesNotShiftTheNextPage(IEventRepository sut)
    {
        var expected = await CreateEventsAsync(sut, () => new Event { OrganizationId = _organizationId });

        var firstPage = await ReadAsync(token: null);
        await sut.CreateAsync(new Event
        {
            OrganizationId = _organizationId,
            Type = EventType.Cipher_ClientViewed,
            Date = _bulkActionDate.AddHours(1),
        });
        var secondPage = await ReadAsync(firstPage.ContinuationToken);

        var returnedIds = firstPage.Data.Concat(secondPage.Data).Select(GetId).ToList();
        Assert.Equal(_pageSize * 2, returnedIds.Distinct().Count());
        Assert.Subset(expected.Select(e => e.Id).ToHashSet(), returnedIds.ToHashSet());

        Task<PagedResult<IEvent>> ReadAsync(string? token) => sut.GetManyByOrganizationAsync(
            _organizationId, _startDate, _endDate, new PageOptions { PageSize = _pageSize, ContinuationToken = token });
    }

    [Theory, DatabaseData(SelfHosted = true)]
    public async Task GetManyByOrganizationAsync_DateOnlyToken_ResumesAtTheNextOlderDate(IEventRepository sut)
    {
        // Tokens held only a date before the id was added, and integrations may still have one stored.
        var events = await CreateEventsAsync(sut, () => new Event { OrganizationId = _organizationId });
        // The page ends on the bulk action, after the newer single event. The date is the returned one, as it was in
        // those tokens, because a Postgres server that is not set to UTC returns a different date than was saved.
        var firstPage = await sut.GetManyByOrganizationAsync(_organizationId, _startDate, _endDate,
            new PageOptions { PageSize = 2 });
        var token = firstPage.Data[1].Date.ToBinary().ToString();

        var result = await sut.GetManyByOrganizationAsync(_organizationId, _startDate, _endDate,
            new PageOptions { PageSize = 100, ContinuationToken = token });

        Assert.Equal(
            events.Where(e => e.Date < _bulkActionDate).OrderByDescending(e => e.Date).Select(e => e.Id),
            result.Data.Select(GetId));
    }

    [Theory, DatabaseData(SelfHosted = true)]
    public async Task GetManyByOrganizationAsync_LaterPageWithAnEarlierEndDate_ResumesFromTheToken(IEventRepository sut)
    {
        var events = await CreateEventsAsync(sut, () => new Event { OrganizationId = _organizationId });
        var firstPage = await sut.GetManyByOrganizationAsync(_organizationId, _startDate, _endDate,
            new PageOptions { PageSize = _pageSize });

        var result = await sut.GetManyByOrganizationAsync(_organizationId, _startDate, _bulkActionDate.AddMinutes(-1.5),
            new PageOptions { PageSize = 100, ContinuationToken = firstPage.ContinuationToken });

        Assert.Equal(
            events.Select(e => e.Id).Except(firstPage.Data.Select(GetId)).Order(),
            result.Data.Select(GetId).Order());
    }

    private static async Task AssertReadsEachEventOnceAsync(IEventRepository sut, Func<Event> createEvent,
        Func<PageOptions, Task<PagedResult<IEvent>>> readPageAsync, int pageSize = _pageSize, Save save = Save.OneAtATime)
    {
        var expected = await CreateEventsAsync(sut, createEvent, save);

        var returned = new List<IEvent>();
        string? token = null;
        do
        {
            var page = await readPageAsync(new PageOptions { PageSize = pageSize, ContinuationToken = token });
            returned.AddRange(page.Data);
            token = page.ContinuationToken;
        } while (token != null && returned.Count <= expected.Count);

        Assert.Equal(expected.Count, returned.Count);
        Assert.Equal(expected.Count, returned.Select(GetId).Distinct().Count());
        Assert.Equal(returned.Select(e => e.Date).OrderDescending(), returned.Select(e => e.Date));
    }

    /// <summary>Creates a bulk action spanning several pages, with single events either side of it.</summary>
    private static async Task<List<Event>> CreateEventsAsync(IEventRepository sut, Func<Event> createEvent,
        Save save = Save.OneAtATime)
    {
        var dates = Enumerable.Repeat(_bulkActionDate, _bulkActionEventCount)
            .Prepend(_bulkActionDate.AddMinutes(1))
            .Append(_bulkActionDate.AddMinutes(-1))
            .Append(_bulkActionDate.AddMinutes(-2));

        var events = new List<Event>();
        foreach (var date in dates)
        {
            var e = createEvent();
            e.Type = EventType.Cipher_ClientViewed;
            e.Date = date;
            events.Add(e);
        }

        var savedInBulk = events.Where((_, i) => save == Save.InBulk || (save == Save.BothWays && i % 2 == 0)).ToList();
        await sut.CreateManyAsync(savedInBulk);
        foreach (var e in events.Except(savedInBulk))
        {
            await sut.CreateAsync(e);
        }

        return events;
    }

    /// <summary>
    /// How the events are saved. SQLite stores the same date as different text for each. Bulk is not the default because
    /// it does not store the provider on SQL Server.
    /// </summary>
    private enum Save
    {
        OneAtATime,
        InBulk,
        BothWays,
    }

    private static Guid GetId(IEvent e) => ((Event)e).Id;
}
