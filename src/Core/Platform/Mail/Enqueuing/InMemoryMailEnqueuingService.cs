using System.Threading.Channels;
using Bit.Core.Models.Mail;

namespace Bit.Core.Platform.Mail.Enqueuing;

/// <summary>
/// Holds mail in memory so the request does not wait for it to send. <see cref="InMemoryMailQueueHostedService"/>
/// sends it. Mail that is still in the queue is lost if the process stops.
/// </summary>
public class InMemoryMailEnqueuingService : IMailEnqueuingService
{
    private readonly Channel<IMailQueueMessage> _channel =
        Channel.CreateUnbounded<IMailQueueMessage>(new UnboundedChannelOptions { SingleReader = true });

    internal ChannelReader<IMailQueueMessage> Reader => _channel.Reader;

    // TryWrite always succeeds here: the channel has no size limit and is never closed.
    public Task EnqueueAsync(IMailQueueMessage message, Func<IMailQueueMessage, Task> fallback)
    {
        _channel.Writer.TryWrite(message);
        return Task.CompletedTask;
    }

    public Task EnqueueManyAsync(IEnumerable<IMailQueueMessage> messages, Func<IMailQueueMessage, Task> fallback)
    {
        foreach (var message in messages)
        {
            _channel.Writer.TryWrite(message);
        }

        return Task.CompletedTask;
    }
}
