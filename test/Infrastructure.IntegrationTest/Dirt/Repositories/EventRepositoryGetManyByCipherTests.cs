using Bit.Core.Enums;
using Bit.Core.Models.Data;
using Bit.Core.Vault.Entities;
using Xunit;
using Event = Bit.Core.Entities.Event;
using IEventRepository = Bit.Core.Repositories.IEventRepository;

namespace Bit.Infrastructure.IntegrationTest.Dirt.Repositories;

/// <summary>
/// Covers <c>GetManyByCipherAsync</c>, which backs an item's event log on self-hosted deployments. It runs on
/// the Dapper implementation for SQL Server and on the EF implementation for the other providers.
/// </summary>
public class EventRepositoryGetManyByCipherTests
{
    [Theory, DatabaseData(SelfHosted = true)]
    public async Task GetManyByCipherAsync_OrganizationCipher_IncludesEventsThatCarryAUserId(IEventRepository sut)
    {
        var organizationId = Guid.NewGuid();
        var cipher = new Cipher { Id = Guid.NewGuid(), OrganizationId = organizationId };
        await sut.CreateManyAsync(
        [
            new Event
            {
                Type = EventType.Cipher_Updated,
                OrganizationId = organizationId,
                CipherId = cipher.Id,
                Date = DateTime.UtcNow.AddMinutes(-2),
            },
            // PAM events record the requester in UserId.
            new Event
            {
                Type = EventType.Pam_AccessRequest_Submitted,
                OrganizationId = organizationId,
                UserId = Guid.NewGuid(),
                CipherId = cipher.Id,
                Date = DateTime.UtcNow.AddMinutes(-1),
            },
            // A different item in the same organization.
            new Event
            {
                Type = EventType.Cipher_Updated,
                OrganizationId = organizationId,
                CipherId = Guid.NewGuid(),
                Date = DateTime.UtcNow,
            },
        ]);

        var events = await ReadEventsAsync(sut, cipher);

        Assert.Equal(
            [EventType.Pam_AccessRequest_Submitted, EventType.Cipher_Updated],
            events.Select(e => e.Type));
    }

    [Theory, DatabaseData(SelfHosted = true)]
    public async Task GetManyByCipherAsync_PersonalCipher_ReturnsOnlyTheOwnersEvents(IEventRepository sut)
    {
        var userId = Guid.NewGuid();
        var cipher = new Cipher { Id = Guid.NewGuid(), UserId = userId };
        await sut.CreateManyAsync(
        [
            new Event
            {
                Type = EventType.Cipher_Updated,
                UserId = userId,
                CipherId = cipher.Id,
                Date = DateTime.UtcNow.AddMinutes(-1),
            },
            // Organization-scoped events for the same id must not leak into a personal item's log.
            new Event
            {
                Type = EventType.Cipher_Deleted,
                OrganizationId = Guid.NewGuid(),
                UserId = userId,
                CipherId = cipher.Id,
                Date = DateTime.UtcNow,
            },
        ]);

        var events = await ReadEventsAsync(sut, cipher);

        Assert.Equal([EventType.Cipher_Updated], events.Select(e => e.Type));
    }

    private static async Task<List<IEvent>> ReadEventsAsync(IEventRepository sut, Cipher cipher)
    {
        var result = await sut.GetManyByCipherAsync(
            cipher,
            DateTime.UtcNow.AddDays(-1),
            DateTime.UtcNow.AddDays(1),
            new PageOptions { PageSize = 100 });
        return result.Data.ToList();
    }
}
