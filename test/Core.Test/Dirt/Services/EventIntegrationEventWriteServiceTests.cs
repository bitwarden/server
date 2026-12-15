using System.Text;
using System.Text.Json;
using Bit.Core.Dirt.Services;
using Bit.Core.Dirt.Services.Implementations;
using Bit.Core.Enums;
using Bit.Core.Models.Data;
using Bit.Test.Common.AutoFixture.Attributes;
using Bit.Test.Common.Helpers;
using NSubstitute;
using Xunit;

namespace Bit.Core.Test.Dirt.Services;

[SutProviderCustomize]
public class EventIntegrationEventWriteServiceTests
{
    private const int _maxBodyBytes = EventIntegrationEventWriteService.MaxMessageBodyBytes;

    private readonly IEventIntegrationPublisher _eventIntegrationPublisher = Substitute.For<IEventIntegrationPublisher>();
    private readonly EventIntegrationEventWriteService Subject;

    public EventIntegrationEventWriteServiceTests()
    {
        Subject = new EventIntegrationEventWriteService(_eventIntegrationPublisher);
    }

    [Theory, BitAutoData]
    public async Task CreateAsync_EventPublishedToEventQueue(EventMessage eventMessage)
    {
        await Subject.CreateAsync(eventMessage);
        await _eventIntegrationPublisher.Received(1).PublishEventAsync(
            body: Arg.Is<string>(body => AssertJsonStringsMatch(eventMessage, body)),
            organizationId: Arg.Is<string>(orgId => eventMessage.OrganizationId.ToString().Equals(orgId)));
    }

    [Theory, BitAutoData]
    public async Task CreateManyAsync_EventsPublishedToEventQueue(IEnumerable<EventMessage> eventMessages)
    {
        var eventMessage = eventMessages.First();
        await Subject.CreateManyAsync(eventMessages);
        await _eventIntegrationPublisher.Received(1).PublishEventAsync(
            body: Arg.Is<string>(body => AssertJsonStringsMatch(eventMessages, body)),
            organizationId: Arg.Is<string>(orgId => eventMessage.OrganizationId.ToString().Equals(orgId)));
    }

    [Fact]
    public async Task CreateManyAsync_EmptyList_DoesNothing()
    {
        await Subject.CreateManyAsync([]);
        await _eventIntegrationPublisher.DidNotReceiveWithAnyArgs().PublishEventAsync(Arg.Any<string>(), Arg.Any<string>());
    }

    [Theory, BitAutoData]
    public async Task CreateManyAsync_EventsFitInOneMessage_BodyIsTheSerializedList(List<EventMessage> eventMessages)
    {
        await Subject.CreateManyAsync(eventMessages);

        var body = PublishedMessages().Single().Body;
        Assert.Equal(JsonSerializer.Serialize<IList<IEvent>>(eventMessages.Cast<IEvent>().ToList()), body);
    }

    [Fact]
    public async Task CreateManyAsync_EventsOverMessageBudget_PublishesFullBatchesUnderBudgetInOrder()
    {
        var events = Enumerable.Range(0, 1000).Select(_ => BuildTypicalEvent()).ToList();

        await Subject.CreateManyAsync(events);

        var messages = PublishedMessages();
        var batches = messages.Select(m => JsonSerializer.Deserialize<List<EventMessage>>(m.Body)).ToList();
        Assert.True(messages.Count > 1);
        Assert.All(messages, m => Assert.InRange(Encoding.UTF8.GetByteCount(m.Body), 1, _maxBodyBytes));
        // Every batch but the last was full: the next event would not have fit.
        var largestEventBytes = events.Max(e => Encoding.UTF8.GetByteCount(JsonSerializer.Serialize<IEvent>(e)));
        Assert.All(messages.SkipLast(1),
            m => Assert.True(Encoding.UTF8.GetByteCount(m.Body) + 1 + largestEventBytes > _maxBodyBytes));
        Assert.Equal(events.Select(e => e.OrganizationUserId),
            batches.SelectMany(batch => batch).Select(e => e.OrganizationUserId));
        Assert.Equal(batches.Select(batch => batch[0].OrganizationId.ToString()),
            messages.Select(m => m.OrganizationId));
    }

    [Fact]
    public async Task CreateManyAsync_EventLargerThanMessageBudget_PublishedAlone()
    {
        var oversized = BuildTypicalEvent();
        oversized.DomainName = new string('x', _maxBodyBytes);
        var events = new List<EventMessage> { BuildTypicalEvent(), oversized, BuildTypicalEvent() };

        await Subject.CreateManyAsync(events);

        var batches = PublishedMessages()
            .Select(m => JsonSerializer.Deserialize<List<EventMessage>>(m.Body))
            .ToList();
        Assert.Equal(new[] { 1, 1, 1 }, batches.Select(batch => batch.Count));
        Assert.Equal(oversized.OrganizationUserId, batches[1][0].OrganizationUserId);
    }

    [Fact]
    public void MaxMessageBodyBytes_LeavesRoomForHeadersUnderTheSmallestMaximumMessageSize()
    {
        // Azure Service Bus Standard's maximum message size, which counts the message's headers and properties.
        const int standardTierMaximumMessageSize = 256 * 1024;

        Assert.InRange(_maxBodyBytes, 1, standardTierMaximumMessageSize - (16 * 1024));
    }

    [Fact]
    public async Task DisposeAsync_DisposesEventIntegrationPublisher()
    {
        await Subject.DisposeAsync();
        await _eventIntegrationPublisher.Received(1).DisposeAsync();
    }

    private static bool AssertJsonStringsMatch(EventMessage expected, string body)
    {
        var actual = JsonSerializer.Deserialize<EventMessage>(body);
        AssertHelper.AssertPropertyEqual(expected, actual, new[] { "IdempotencyId" });
        return true;
    }

    private static bool AssertJsonStringsMatch(IEnumerable<EventMessage> expected, string body)
    {
        using var actual = JsonSerializer.Deserialize<IEnumerable<EventMessage>>(body).GetEnumerator();

        foreach (var expectedMessage in expected)
        {
            actual.MoveNext();
            AssertHelper.AssertPropertyEqual(expectedMessage, actual.Current, new[] { "IdempotencyId" });
        }
        return true;
    }

    private List<(string Body, string OrganizationId)> PublishedMessages() =>
        _eventIntegrationPublisher.ReceivedCalls()
            .Where(call => call.GetMethodInfo().Name == nameof(IEventIntegrationPublisher.PublishEventAsync))
            .Select(call => ((string)call.GetArguments()[0], (string)call.GetArguments()[1]))
            .ToList();

    private static EventMessage BuildTypicalEvent() => new()
    {
        OrganizationId = Guid.NewGuid(),
        OrganizationUserId = Guid.NewGuid(),
        UserId = Guid.NewGuid(),
        ActingUserId = Guid.NewGuid(),
        Type = EventType.OrganizationUser_Revoked,
        DeviceType = DeviceType.ChromeBrowser,
        IpAddress = "203.0.113.10",
        Date = DateTime.UtcNow,
    };
}
