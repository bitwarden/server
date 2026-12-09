using Bit.Core.Enums;
using Bit.Core.Models;
using Bit.Core.Platform.Push;
using Bit.Core.Repositories;
using Microsoft.Extensions.Logging;

namespace Bit.Services.Pam.Services;

public class ApproverInboxNotifier : IApproverInboxNotifier
{
    private readonly ICollectionRepository _collectionRepository;
    private readonly IPushNotificationService _pushNotificationService;
    private readonly ILogger<ApproverInboxNotifier> _logger;

    public ApproverInboxNotifier(
        ICollectionRepository collectionRepository,
        IPushNotificationService pushNotificationService,
        ILogger<ApproverInboxNotifier> logger)
    {
        _collectionRepository = collectionRepository;
        _pushNotificationService = pushNotificationService;
        _logger = logger;
    }

    // Best effort: the state change is already committed, so a failed push must not fail the caller.
    public async Task NotifyCollectionApproversAsync(Guid collectionId)
    {
        ICollection<Guid> userIds;
        try
        {
            userIds = await _collectionRepository.GetManagingUserIdsAsync(collectionId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "PAM approver inbox push: failed to resolve approvers of collection {CollectionId}.",
                collectionId);
            return;
        }

        foreach (var userId in userIds)
        {
            try
            {
                await _pushNotificationService.PushAsync(new PushNotification<UserPushNotification>
                {
                    Type = PushType.RefreshApproverInbox,
                    Target = NotificationTarget.User,
                    TargetId = userId,
                    Payload = new UserPushNotification
                    {
                        UserId = userId,
                        Date = DateTime.UtcNow,
                    },
                    ExcludeCurrentContext = false,
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "PAM approver inbox push to user {UserId} failed.", userId);
            }
        }
    }
}
