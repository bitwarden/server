using Bit.Core.Enums;
using Bit.Core.Models;
using Bit.Core.Platform.Push;
using Microsoft.Extensions.Logging;

namespace Bit.Services.Pam.Services;

public class RequesterNotifier : IRequesterNotifier
{
    private readonly IPushNotificationService _pushNotificationService;

    private readonly ILogger<RequesterNotifier> _logger;

    public RequesterNotifier(IPushNotificationService pushNotificationService, ILogger<RequesterNotifier> logger)
    {
        _pushNotificationService = pushNotificationService;
        _logger = logger;
    }

    // Best effort: the state change is already committed, so a failed push must not fail the caller.
    public async Task NotifyRequesterAsync(Guid requesterId)
    {
        try
        {
            await _pushNotificationService.PushAsync(new PushNotification<UserPushNotification>
            {
                Type = PushType.RefreshAccessRequest,
                Target = NotificationTarget.User,
                TargetId = requesterId,
                Payload = new UserPushNotification
                {
                    UserId = requesterId,
                    Date = DateTime.UtcNow,
                },
                ExcludeCurrentContext = false,
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "PAM requester push to user {UserId} failed.", requesterId);
        }
    }
}
