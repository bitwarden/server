using Bit.Core.Enums;
using Bit.Core.Models.Data;
using Bit.Core.Repositories;
using Bit.Infrastructure.EntityFramework;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using EfEventRepository = Bit.Infrastructure.EntityFramework.Repositories.EventRepository;
using Event = Bit.Core.Entities.Event;

namespace Bit.Infrastructure.IntegrationTest.Dirt.Repositories;

/// <summary>
/// Covers paging on a Postgres server that is not set to UTC. It saves event dates shifted by its UTC offset, and shifts
/// the dates to search between in the same way, so searching for the original date must keep working too.
/// </summary>
public class EventRepositoryTimeZoneTests
{
    private const int _pageSize = 3;

    private static readonly DateTime _newestDate = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    [Theory, DatabaseData(SelfHosted = true)]
    public Task GetManyByOrganizationAsync_ServerAheadOfUtc_ReturnsEachMatchOnce(Database database) =>
        AssertReturnsEachMatchOnceAsync(database, "Europe/Berlin");

    [Theory, DatabaseData(SelfHosted = true)]
    public Task GetManyByOrganizationAsync_ServerBehindUtc_ReturnsEachMatchOnce(Database database) =>
        AssertReturnsEachMatchOnceAsync(database, "America/New_York");

    [Theory, DatabaseData(SelfHosted = true)]
    public Task GetManyByOrganizationAsync_DateOnlyTokenAheadOfUtc_ResumesAtTheNextOlderDate(Database database) =>
        AssertDateOnlyTokenResumesAtTheNextOlderDateAsync(database, "Europe/Berlin");

    [Theory, DatabaseData(SelfHosted = true)]
    public Task GetManyByOrganizationAsync_DateOnlyTokenBehindUtc_ResumesAtTheNextOlderDate(Database database) =>
        AssertDateOnlyTokenResumesAtTheNextOlderDateAsync(database, "America/New_York");

    private static async Task AssertDateOnlyTokenResumesAtTheNextOlderDateAsync(Database database, string timeZone)
    {
        // Arrange
        await using var services = CreateServices(database, timeZone);
        IEventRepository sut = ActivatorUtilities.CreateInstance<EfEventRepository>(services);
        var organizationId = Guid.NewGuid();
        var events = await CreateEventsAsync(sut, organizationId);
        var startDate = _newestDate.AddDays(-1);
        var firstPage = await sut.GetManyByOrganizationAsync(organizationId, startDate, _newestDate,
            new PageOptions { PageSize = 2 });
        var token = firstPage.Data.Last().Date.ToBinary().ToString();

        // Act
        var result = await sut.GetManyByOrganizationAsync(organizationId, startDate, _newestDate,
            new PageOptions { PageSize = 100, ContinuationToken = token });

        // Assert
        Assert.Equal(
            events.Where(e => e.Date < _newestDate).Select(e => e.Id).Order(),
            result.Data.Select(e => ((Event)e).Id).Order());
    }

    private static async Task AssertReturnsEachMatchOnceAsync(Database database, string timeZone)
    {
        // Arrange
        await using var services = CreateServices(database, timeZone);
        IEventRepository sut = ActivatorUtilities.CreateInstance<EfEventRepository>(services);
        var organizationId = Guid.NewGuid();
        var events = await CreateEventsAsync(sut, organizationId);
        var startDate = _newestDate.AddHours(-4);
        var endDate = _newestDate.AddHours(-2);

        // Act
        var returned = new List<Guid>();
        string? token = null;
        do
        {
            var page = await sut.GetManyByOrganizationAsync(organizationId, startDate, endDate,
                new PageOptions { PageSize = _pageSize, ContinuationToken = token });
            returned.AddRange(page.Data.Select(e => ((Event)e).Id));
            token = page.ContinuationToken;
        } while (token != null && returned.Count <= events.Count);

        // Assert
        Assert.Equal(
            events.Where(e => e.Date >= startDate && e.Date <= endDate).Select(e => e.Id).Order(),
            returned.Order());
    }

    /// <summary>
    /// Creates pairs of events, closer together than the time zones are to UTC, so that a shifted date finds other events.
    /// </summary>
    private static async Task<List<Event>> CreateEventsAsync(IEventRepository sut, Guid organizationId)
    {
        var events = Enumerable.Range(0, 48)
            .Select(i => new Event
            {
                OrganizationId = organizationId,
                Type = EventType.Cipher_ClientViewed,
                Date = _newestDate.AddMinutes(-15 * (i / 2)),
            })
            .ToList();
        foreach (var e in events)
        {
            await sut.CreateAsync(e);
        }

        return events;
    }

    private static ServiceProvider CreateServices(Database database, string timeZone)
    {
        Assert.SkipWhen(database.Type != SupportedDatabaseProviders.Postgres,
            "Only Postgres converts dates using a time zone setting.");

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.SetupEntityFramework($"{database.ConnectionString};Timezone={timeZone}", database.Type);
        return services.BuildServiceProvider();
    }
}
