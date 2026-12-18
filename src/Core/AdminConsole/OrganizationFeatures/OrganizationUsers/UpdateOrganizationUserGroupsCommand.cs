using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.Interfaces;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Core.Tools.SendFeatures.Services.Interfaces;

namespace Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers;

public class UpdateOrganizationUserGroupsCommand : IUpdateOrganizationUserGroupsCommand
{
    private readonly IEventService _eventService;
    private readonly IOrganizationUserRepository _organizationUserRepository;
    private readonly TimeProvider _timeProvider;
    private readonly IItemSendAccessReconciler _itemSendAccessReconciler;

    public UpdateOrganizationUserGroupsCommand(
        IEventService eventService,
        IOrganizationUserRepository organizationUserRepository,
        TimeProvider timeProvider,
        IItemSendAccessReconciler itemSendAccessReconciler)
    {
        _eventService = eventService;
        _organizationUserRepository = organizationUserRepository;
        _timeProvider = timeProvider;
        _itemSendAccessReconciler = itemSendAccessReconciler;
    }

    public async Task UpdateUserGroupsAsync(OrganizationUser organizationUser, IEnumerable<Guid> groupIds)
    {
        await _organizationUserRepository.UpdateGroupsAsync(organizationUser.Id, groupIds, _timeProvider.GetUtcNow().UtcDateTime);
        await _eventService.LogOrganizationUserEventAsync(organizationUser, EventType.OrganizationUser_UpdatedGroups);

        if (organizationUser.UserId.HasValue)
        {
            await _itemSendAccessReconciler.ReconcileForUsersAsync(new[] { organizationUser.UserId.Value });
        }
    }
}
