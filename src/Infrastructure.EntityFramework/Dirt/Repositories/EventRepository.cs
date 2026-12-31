using System.Linq.Expressions;
using AutoMapper;
using Bit.Core.Models.Data;
using Bit.Core.Repositories;
using Bit.Core.SecretsManager.Entities;
using Bit.Infrastructure.EntityFramework.Models;
using Bit.Infrastructure.EntityFramework.Repositories.Queries;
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
            await dbContext.BulkCopyAsync(entityEvents);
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
        var isPostgres = dbContext.Database.IsNpgsql();

        // SQLite stores dates as text, and bulk saves write the same date differently (".120" rather than ".12"), so
        // dates are matched as a range instead of for equality. The range is the smallest step that each database stores.
        var dateStep = dbContext.Database.IsSqlite() ? TimeSpan.FromTicks(1) : TimeSpan.FromMicroseconds(1);

        // Includes the events on the cursor's date, because some of them may not have been returned yet.
        // Postgres gets the latest date and a filter of its own, because the queries can't send a date with its time zone.
        // Without any date, they would limit later pages to the end date.
        var query = isPostgres && cursor is not null
            ? createQuery(DateTime.MaxValue).Run(dbContext).Where(IsBefore(cursor.Date + dateStep, isPostgres))
            : createQuery(cursor?.Date + dateStep).Run(dbContext);

        var remaining = query;
        if (cursor is { Id: { } cursorId })
        {
            remaining = query.Where(IsBeforeOrHasLowerId(cursor.Date, cursorId, isPostgres));
        }
        else if (cursor is not null)
        {
            remaining = query.Where(IsBefore(cursor.Date, isPostgres));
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
            var lastDateCount = events.Count(e => e.Date == lastDate);

            // Not built on the remaining events, because MySQL is then more likely to scan the table by id.
            var lastDateQuery = query.Where(IsInRange(lastDate, lastDate + dateStep, isPostgres));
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

    // These compare events with a date that was read from the database, such as a cursor's. Postgres takes a date sent
    // without a time zone to be in the server's own, so on a server that is not set to UTC, dates are shifted when they
    // are saved. The dates to search between are shifted in the same way, so they match. A date that was read back is
    // already shifted, so it is sent with its time zone to stop Postgres from shifting it again.

    private static Expression<Func<Event, bool>> IsBefore(DateTime date, bool isPostgres)
    {
        if (!isPostgres)
        {
            return e => e.Date < date;
        }

        var exactDate = new DateTimeOffset(date);
        return e => (DateTimeOffset)e.Date < exactDate;
    }

    private static Expression<Func<Event, bool>> IsBeforeOrHasLowerId(DateTime date, Guid id, bool isPostgres)
    {
        if (!isPostgres)
        {
            return e => e.Date < date || e.Id.CompareTo(id) < 0;
        }

        var exactDate = new DateTimeOffset(date);
        return e => (DateTimeOffset)e.Date < exactDate || e.Id.CompareTo(id) < 0;
    }

    private static Expression<Func<Event, bool>> IsInRange(DateTime start, DateTime end, bool isPostgres)
    {
        if (!isPostgres)
        {
            return e => e.Date >= start && e.Date < end;
        }

        var exactStart = new DateTimeOffset(start);
        var exactEnd = new DateTimeOffset(end);
        return e => (DateTimeOffset)e.Date >= exactStart && (DateTimeOffset)e.Date < exactEnd;
    }
}
