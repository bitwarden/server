using Bit.Core.Models.Mail;
using Bit.Core.Platform.Mail.Enqueuing;
using Bit.Core.Services;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Bit.Core.Test.Platform.Mail.Enqueuing;

public class InMemoryMailQueueHostedServiceTests
{
    private readonly InMemoryMailEnqueuingService _queue = new();
    private readonly IMailService _mailService = Substitute.For<IMailService>();
    private readonly InMemoryMailQueueHostedService _sut;

    public InMemoryMailQueueHostedServiceTests()
    {
        _sut = new InMemoryMailQueueHostedService(_queue, _mailService,
            Substitute.For<ILogger<InMemoryMailQueueHostedService>>());
    }

    [Fact]
    public async Task EnqueueManyAsync_ServiceNotStarted_DoesNotCallFallback()
    {
        var fallbackCalled = false;

        await _queue.EnqueueManyAsync(CreateMessages(2), _ =>
        {
            fallbackCalled = true;
            return Task.CompletedTask;
        });

        Assert.False(fallbackCalled);
    }

    [Fact]
    public async Task ExecuteAsync_MessageEnqueuedWhileRunning_SendsMessage()
    {
        var message = Substitute.For<IMailQueueMessage>();
        var sent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _mailService.SendEnqueuedMailMessageAsync(message).Returns(_ =>
        {
            sent.TrySetResult();
            return Task.CompletedTask;
        });
        await _sut.StartAsync(CancellationToken.None);

        await _queue.EnqueueAsync(message, _ => Task.CompletedTask);

        await sent.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal([message], SendAttempts());
        await _sut.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task StopAsync_MessagesStillQueued_SendsAllMessages()
    {
        var blocker = Substitute.For<IMailQueueMessage>();
        var queued = CreateMessages(2);
        var sending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _mailService.SendEnqueuedMailMessageAsync(blocker).Returns(_ =>
        {
            sending.TrySetResult();
            return release.Task;
        });
        await _sut.StartAsync(CancellationToken.None);
        await _queue.EnqueueAsync(blocker, _ => Task.CompletedTask);
        await _queue.EnqueueManyAsync(queued, _ => Task.CompletedTask);
        await sending.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var stopping = _sut.StopAsync(CancellationToken.None);
        release.TrySetResult();
        await stopping.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal([blocker, .. queued], SendAttempts());
    }

    [Fact]
    public async Task ExecuteAsync_SendThrows_SendsRemainingMessages()
    {
        var messages = CreateMessages(3);
        var lastSent = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _mailService.SendEnqueuedMailMessageAsync(messages[0])
            .ThrowsAsync(new InvalidOperationException("SMTP unavailable"));
        _mailService.SendEnqueuedMailMessageAsync(messages[^1]).Returns(_ =>
        {
            lastSent.TrySetResult();
            return Task.CompletedTask;
        });
        await _sut.StartAsync(CancellationToken.None);

        await _queue.EnqueueManyAsync(messages, _ => Task.CompletedTask);

        await lastSent.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(messages, SendAttempts());
        await _sut.StopAsync(CancellationToken.None);
    }

    private IEnumerable<IMailQueueMessage> SendAttempts() =>
        _mailService.ReceivedCalls()
            .Where(call => call.GetMethodInfo().Name == nameof(IMailService.SendEnqueuedMailMessageAsync))
            .Select(call => (IMailQueueMessage)call.GetArguments()[0]!);

    private static List<IMailQueueMessage> CreateMessages(int count) =>
        Enumerable.Range(0, count).Select(_ => Substitute.For<IMailQueueMessage>()).ToList();
}
