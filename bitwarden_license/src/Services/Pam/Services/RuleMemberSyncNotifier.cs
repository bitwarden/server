using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Enums;
using Bit.Core.Platform.Push;
using Bit.Core.Repositories;

namespace Bit.Services.Pam.Services;

public class RuleMemberSyncNotifier : IRuleMemberSyncNotifier
{
    private readonly ICollectionRepository _collectionRepository;
    private readonly IGroupRepository _groupRepository;
    private readonly IOrganizationUserRepository _organizationUserRepository;
    private readonly IPushNotificationService _pushNotificationService;
    private readonly ILogger<RuleMemberSyncNotifier> _logger;

    public RuleMemberSyncNotifier(
        ICollectionRepository collectionRepository,
        IGroupRepository groupRepository,
        IOrganizationUserRepository organizationUserRepository,
        IPushNotificationService pushNotificationService,
        ILogger<RuleMemberSyncNotifier> logger)
    {
        _collectionRepository = collectionRepository;
        _groupRepository = groupRepository;
        _organizationUserRepository = organizationUserRepository;
        _pushNotificationService = pushNotificationService;
        _logger = logger;
    }

    public async Task NotifyCollectionMembersAsync(Guid organizationId, IReadOnlyCollection<Guid> collectionIds)
    {
        if (collectionIds.Count == 0)
        {
            return;
        }

        try
        {
            var userIds = await GetMemberUserIdsAsync(organizationId, collectionIds);
            foreach (var userId in userIds)
            {
                await PushToUserAsync(userId);
            }
        }
        catch (Exception ex)
        {
            // The rule change is already committed, so a failed lookup must not fail the request.
            _logger.LogWarning(ex, "Failed to notify the members of {Count} collection(s) in organization " +
                "{OrganizationId} after an access rule change.", collectionIds.Count, organizationId);
        }
    }

    /// <summary>
    /// The users the account revision date bump reaches: confirmed organization users assigned to a collection
    /// directly or through a group.
    /// </summary>
    private async Task<HashSet<Guid>> GetMemberUserIdsAsync(Guid organizationId, IReadOnlyCollection<Guid> collectionIds)
    {
        var organizationUserIds = new HashSet<Guid>();
        var groupIds = new HashSet<Guid>();
        foreach (var collectionId in collectionIds.Distinct())
        {
            var (collection, access) = await _collectionRepository.GetByIdWithAccessAsync(collectionId);
            if (collection is null || collection.OrganizationId != organizationId)
            {
                continue;
            }

            organizationUserIds.UnionWith(access.Users.Select(u => u.Id));
            groupIds.UnionWith(access.Groups.Select(g => g.Id));
        }

        foreach (var groupId in groupIds)
        {
            organizationUserIds.UnionWith(await _groupRepository.GetManyUserIdsByIdAsync(groupId));
        }

        if (organizationUserIds.Count == 0)
        {
            return [];
        }

        var organizationUsers = await _organizationUserRepository.GetManyAsync(organizationUserIds);
        return organizationUsers
            .Where(ou => ou.OrganizationId == organizationId && ou.Status == OrganizationUserStatusType.Confirmed)
            .Where(ou => ou.UserId.HasValue)
            .Select(ou => ou.UserId!.Value)
            .ToHashSet();
    }

    private async Task PushToUserAsync(Guid userId)
    {
        try
        {
            await _pushNotificationService.PushSyncVaultAsync(userId);
        }
        catch (Exception ex)
        {
            // One user's failed push must not keep the others from being notified.
            _logger.LogWarning(ex, "Failed to push a vault sync to user {UserId} after an access rule change.", userId);
        }
    }
}
