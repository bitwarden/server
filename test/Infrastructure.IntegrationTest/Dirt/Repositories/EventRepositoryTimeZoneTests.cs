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
/// Event dates are UTC whatever time zone a Postgres server is set to. A date sent without a time zone is read as being
/// in the server's, which saves the event at the wrong time and moves the position that the next page resumes from.
/// </summary>
public class EventRepositoryTimeZoneTests
{
    private const int _pageSize = 3;

    private static readonly DateTime _newestDate = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    [Theory, DatabaseData(SelfHosted = true)]
    public Task GetManyByOrganizationAsync_ServerAheadOfUtc_ReturnsEachEventOnceWithItsDate(Database database) =>
        AssertReadsEachEventOnceWithItsDateAsync(database, "Europe/Berlin");

    [Theory, DatabaseData(SelfHosted = true)]
    public Task GetManyByOrganizationAsync_ServerBehindUtc_ReturnsEachEventOnceWithItsDate(Database database) =>
        AssertReadsEachEventOnceWithItsDateAsync(database, "America/New_York");

    private static async Task AssertReadsEachEventOnceWithItsDateAsync(Database database, string timeZone)
    {
        Assert.SkipWhen(database.Type != SupportedDatabaseProviders.Postgres,
            "Only Postgres converts dates using a time zone setting.");

        await using var services = CreateServices($"{database.ConnectionString};Timezone={timeZone}");
        IEventRepository sut = ActivatorUtilities.CreateInstance<EfEventRepository>(services);

        var organizationId = Guid.NewGuid();
        // Closer together than the time zones are to UTC, so that a page resuming at a shifted date is noticed.
        var events = Enumerable.Range(0, _pageSize * 4)
            .Select(i => new Event
            {
                OrganizationId = organizationId,
                Type = EventType.Cipher_ClientViewed,
                Date = _newestDate.AddMinutes(-30 * i),
            })
            .ToList();
        // Single and bulk saves send the date in different ways.
        await sut.CreateAsync(events[0]);
        await sut.CreateManyAsync(events.Skip(1));

        var returned = new List<IEvent>();
        string? token = null;
        do
        {
            var page = await sut.GetManyByOrganizationAsync(organizationId, _newestDate.AddDays(-1), _newestDate,
                new PageOptions { PageSize = _pageSize, ContinuationToken = token });
            returned.AddRange(page.Data);
            token = page.ContinuationToken;
        } while (token != null && returned.Count <= events.Count);

        Assert.Equal(events.Select(e => e.Date), returned.Select(e => e.Date));
    }

    private static ServiceProvider CreateServices(string connectionString)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.SetupEntityFramework(connectionString, SupportedDatabaseProviders.Postgres);
        return services.BuildServiceProvider();
    }
}
