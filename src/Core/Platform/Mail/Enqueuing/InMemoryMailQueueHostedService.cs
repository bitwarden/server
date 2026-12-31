using Bit.Core.Models.Mail;
using Bit.Core.Services;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Bit.Core.Platform.Mail.Enqueuing;

/// <summary>
/// Sends the mail queued by <see cref="InMemoryMailEnqueuingService"/>, one message at a time.
/// </summary>
public class InMemoryMailQueueHostedService : BackgroundService
{
    private readonly InMemoryMailEnqueuingService _queue;
    private readonly IMailService _mailService;
    private readonly ILogger<InMemoryMailQueueHostedService> _logger;

    public InMemoryMailQueueHostedService(
        InMemoryMailEnqueuingService queue,
        IMailService mailService,
        ILogger<InMemoryMailQueueHostedService> logger)
    {
        _queue = queue;
        _mailService = mailService;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var message in _queue.Reader.ReadAllAsync(stoppingToken))
            {
                await SendAsync(message);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown started. The loop below sends what is left.
        }

        // Send the mail that is still in the queue. The host stops waiting after its shutdown timeout.
        while (_queue.Reader.TryRead(out var message))
        {
            await SendAsync(message);
        }
    }

    private async Task SendAsync(IMailQueueMessage message)
    {
        try
        {
            await _mailService.SendEnqueuedMailMessageAsync(message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send queued mail with template {TemplateName}.", message.TemplateName);
        }
    }
}
