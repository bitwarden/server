using AutoMapper;
using Bit.Core.Models.Data;
using Bit.Core.Repositories;
using Bit.Core.SecretsManager.Entities;
using Bit.Infrastructure.EntityFramework.Models;
using Bit.Infrastructure.EntityFramework.Repositories.Queries;
using LinqToDB.Data;
using LinqToDB.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Cipher = Bit.Core.Vault.Entities.Cipher;

#nullable enable

namespace Bit.Infrastructure.EntityFramework.Repositories;

public class EventRepository : Repository<Core.Entities.Event, Event, Guid>, IEventRepository
{
    public EventRepository(IServiceScopeFactory serviceScopeFactory, IMapper mapper)
        : base(serviceScopeFactory, mapper, (DatabaseContext context) => context.Events)
    { }

    public async Task CreateAsync(IEvent e)
    {
        if (e is not Core.Entities.Event ev)
        {
            ev = new Core.Entities.Event(e);
        }

        await base.CreateAsync(ev);
    }

    public async Task CreateManyAsync(IEnumerable<IEvent> entities)
    {
        if (entities is null || !entities.Any())
        {
            return;
        }

        if (!entities.Skip(1).Any())
        {
            await CreateAsync(entities.First());
            return;
        }

        using (var scope = ServiceScopeFactory.CreateScope())
        {
            var dbContext = GetDatabaseContext(scope);
            var tableEvents = entities.Select(e => e as Core.Entities.Event ?? new Core.Entities.Event(e));
            var entityEvents = Mapper.Map<List<Event>>(tableEvents);
            entityEvents.ForEach(e => e.SetNewId());
            // As parameters on Postgres. Otherwise the dates are written into the statement without a time zone, and
            // Postgres reads them as being in the server's time zone instead of UTC.
            var options = new BulkCopyOptions { UseParameters = dbContext.Database.IsNpgsql() };
            await dbContext.BulkCopyAsync(options, entityEvents);
        }
    }

    public async Task<int> DeleteManyByOrganizationIdAsync(Guid organizationId, CancellationToken cancellationToken = default)
    {
        // Bounded per call so the calling job can refresh its claim lease and persist progress
        // between calls; the caller loops until 0 is returned. The ids are selected first because
        // ExecuteDelete with a row limit does not translate on every EF provider we support.
        const int maxRows = 1000;

        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);

        var ids = await dbContext.Events
            .Where(e => e.OrganizationId == organizationId)
            .Select(e => e.Id)
            .Take(maxRows)
            .ToListAsync(cancellationToken);

        if (ids.Count == 0)
        {
            return 0;
        }

        return await dbContext.Events
            .Where(e => ids.Contains(e.Id))
            .ExecuteDeleteAsync(cancellationToken);
    }

    public async Task<PagedResult<IEvent>> GetManyByOrganizationServiceAccountAsync(Guid organizationId, Guid serviceAccountId,
        DateTime startDate, DateTime endDate,
        PageOptions pageOptions)
    {
        return await GetPageAsync(pageOptions,
            beforeDate => new EventReadPageByOrganizationIdServiceAccountIdQuery(organizationId, serviceAccountId, startDate, endDate, beforeDate));
    }

    public async Task<PagedResult<IEvent>> GetManyBySendAsync(Guid organizationId, Guid sendId,
        DateTime startDate, DateTime endDate, PageOptions pageOptions)
    {
        return await GetPageAsync(pageOptions,
            beforeDate => new EventReadPageBySendIdQuery(organizationId, sendId, startDate, endDate, beforeDate));
    }

    public async Task<PagedResult<IEvent>> GetManyBySecretAsync(Secret secret,
        DateTime startDate, DateTime endDate, PageOptions pageOptions)
    {
        return await GetPageAsync(pageOptions,
            beforeDate => new EventReadPageBySecretQuery(secret, startDate, endDate, beforeDate));
    }

    public async Task<PagedResult<IEvent>> GetManyByProjectAsync(Project project,
    DateTime startDate, DateTime endDate, PageOptions pageOptions)
    {
        return await GetPageAsync(pageOptions,
            beforeDate => new EventReadPageByProjectQuery(project, startDate, endDate, beforeDate));
    }

    public async Task<PagedResult<IEvent>> GetManyByCipherAsync(Cipher cipher, DateTime startDate, DateTime endDate, PageOptions pageOptions)
    {
        return await GetPageAsync(pageOptions,
            beforeDate => new EventReadPageByCipherIdQuery(cipher, startDate, endDate, beforeDate));
    }

    public async Task<PagedResult<IEvent>> GetManyByOrganizationActingUserAsync(Guid organizationId, Guid actingUserId, DateTime startDate, DateTime endDate, PageOptions pageOptions)
    {
        return await GetPageAsync(pageOptions,
            beforeDate => new EventReadPageByOrganizationIdActingUserIdQuery(organizationId, actingUserId, startDate, endDate, beforeDate));
    }

    public async Task<PagedResult<IEvent>> GetManyByProviderAsync(Guid providerId, DateTime startDate, DateTime endDate, PageOptions pageOptions)
    {
        return await GetPageAsync(pageOptions,
            beforeDate => new EventReadPageByProviderIdQuery(providerId, startDate, endDate, beforeDate));
    }

    public async Task<PagedResult<IEvent>> GetManyByProviderActingUserAsync(Guid providerId, Guid actingUserId,
        DateTime startDate, DateTime endDate, PageOptions pageOptions)
    {
        return await GetPageAsync(pageOptions,
            beforeDate => new EventReadPageByProviderIdActingUserIdQuery(providerId, actingUserId, startDate, endDate, beforeDate));
    }

    public async Task<PagedResult<IEvent>> GetManyByOrganizationAsync(Guid organizationId, DateTime startDate, DateTime endDate, PageOptions pageOptions)
    {
        return await GetPageAsync(pageOptions,
            beforeDate => new EventReadPageByOrganizationIdQuery(organizationId, startDate, endDate, beforeDate));
    }

    public async Task<PagedResult<IEvent>> GetManyByUserAsync(Guid userId, DateTime startDate, DateTime endDate, PageOptions pageOptions)
    {
        return await GetPageAsync(pageOptions,
            beforeDate => new EventReadPageByUserIdQuery(userId, startDate, endDate, beforeDate));
    }

    /// <param name="pageOptions">The page to read.</param>
    /// <param name="createQuery">
    /// Creates the query for the events to page through. It takes the date that they must be before, or null for the
    /// first page.
    /// </param>
    private async Task<PagedResult<IEvent>> GetPageAsync(PageOptions pageOptions,
        Func<DateTime?, IQuery<Event>> createQuery)
    {
        var cursor = EventPageCursor.Parse(pageOptions.ContinuationToken);

        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);

        // SQLite stores dates as text, and bulk saves write the same date differently (".120" rather than ".12"), so
        // dates are matched as a range instead of for equality. The range is the smallest step that each database stores.
        var dateStep = dbContext.Database.IsSqlite() ? TimeSpan.FromTicks(1) : TimeSpan.FromMicroseconds(1);

        // Includes the events on the cursor's date, because some of them may not have been returned yet.
        var query = createQuery(cursor?.Date + dateStep).Run(dbContext);

        var remaining = query;
        if (cursor is { Id: { } cursorId })
        {
            remaining = query.Where(e => e.Date < cursor.Date || e.Id.CompareTo(cursorId) < 0);
        }
        else if (cursor is not null)
        {
            remaining = query.Where(e => e.Date < cursor.Date);
        }

        // Ordered by date alone, because no index covers both the date and the id. Ordering by both here would sort
        // every matching event.
        var events = await remaining
            .OrderByDescending(e => e.Date)
            .Take(pageOptions.PageSize)
            .ToListAsync();

        var result = new PagedResult<IEvent>();
        if (events.Count > 0 && events.Count >= pageOptions.PageSize)
        {
            // More events may share the page's last date than fit on the page. Choosing those by id makes the page end
            // at a position that the next one can resume from.
            var lastDate = events.Last().Date;
            var lastDateEnd = lastDate + dateStep;
            var lastDateCount = events.Count(e => e.Date == lastDate);

            // Not built on the remaining events, because MySQL is then more likely to scan the table by id.
            var lastDateQuery = query.Where(e => e.Date >= lastDate && e.Date < lastDateEnd);
            if (cursor?.Date == lastDate && cursor.Id is { } lastDateCursorId)
            {
                lastDateQuery = lastDateQuery.Where(e => e.Id.CompareTo(lastDateCursorId) < 0);
            }

            // By date first, or MySQL may search the whole table in id order. Not on SQLite, where the same date can be
            // stored as different text and would sort apart.
            var orderedLastDateQuery = dbContext.Database.IsSqlite()
                ? lastDateQuery.OrderByDescending(e => e.Id)
                : lastDateQuery.OrderByDescending(e => e.Date).ThenByDescending(e => e.Id);
            var lastDateEvents = await orderedLastDateQuery.Take(lastDateCount).ToListAsync();

            // Keeps the events already read if they cannot be found again, for example because they were just deleted.
            if (lastDateEvents.Count == lastDateCount)
            {
                events.RemoveAll(e => e.Date == lastDate);
                events.AddRange(lastDateEvents);
            }

            result.ContinuationToken = EventPageCursor.CreateToken(events.Last());
        }

        result.Data.AddRange(events);
        return result;
    }
}
