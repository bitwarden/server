using System.Text;
using System.Text.Json;
using Bit.Core.Models.Data;
using Bit.Core.Services;

namespace Bit.Core.Dirt.Services.Implementations;

public class EventIntegrationEventWriteService : IEventWriteService, IAsyncDisposable
{
    /// <summary>
    /// The largest message body, in bytes, sent for a batch of events.
    /// </summary>
    /// <remarks>
    /// 90% of 256 KB, the smallest maximum message size of any supported bus (Azure Service Bus Standard). The rest
    /// is left for the message's headers and properties.
    /// </remarks>
    internal const int MaxMessageBodyBytes = 256 * 1024 * 9 / 10;

    private readonly IEventIntegrationPublisher _eventIntegrationPublisher;

    public EventIntegrationEventWriteService(IEventIntegrationPublisher eventIntegrationPublisher)
    {
        _eventIntegrationPublisher = eventIntegrationPublisher;
    }

    public async Task CreateAsync(IEvent e)
    {
        var body = JsonSerializer.Serialize(e);
        await _eventIntegrationPublisher.PublishEventAsync(body: body, organizationId: e.OrganizationId?.ToString());
    }

    public async Task CreateManyAsync(IEnumerable<IEvent> events)
    {
        var batch = new List<string>();
        var batchBytes = 0;
        string? organizationId = null;

        foreach (var e in events)
        {
            var json = JsonSerializer.Serialize(e);
            var jsonBytes = Encoding.UTF8.GetByteCount(json);

            // The body is "[" + the batch joined by "," + "]"; an event too big on its own is still sent alone.
            if (batch.Count > 0 && batchBytes + jsonBytes + batch.Count + 2 > MaxMessageBodyBytes)
            {
                await PublishBatchAsync(batch, organizationId);
                batch.Clear();
                batchBytes = 0;
            }

            if (batch.Count == 0)
            {
                organizationId = e.OrganizationId?.ToString();
            }

            batch.Add(json);
            batchBytes += jsonBytes;
        }

        if (batch.Count > 0)
        {
            await PublishBatchAsync(batch, organizationId);
        }
    }

    private Task PublishBatchAsync(List<string> serializedEvents, string? organizationId) =>
        _eventIntegrationPublisher.PublishEventAsync(
            body: string.Concat("[", string.Join(',', serializedEvents), "]"),
            organizationId: organizationId);

    public async ValueTask DisposeAsync()
    {
        await _eventIntegrationPublisher.DisposeAsync();
    }
}
