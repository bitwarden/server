using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.OrganizationFeatures.Groups.Interfaces;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.Services;
using Bit.Core.Tools.SendFeatures.Services.Interfaces;

namespace Bit.Core.AdminConsole.OrganizationFeatures.Groups;

public class DeleteGroupCommand : IDeleteGroupCommand
{
    private readonly IGroupRepository _groupRepository;
    private readonly IEventService _eventService;
    private readonly IItemSendAccessReconciler _itemSendAccessReconciler;

    public DeleteGroupCommand(
        IGroupRepository groupRepository,
        IEventService eventService,
        IItemSendAccessReconciler itemSendAccessReconciler)
    {
        _groupRepository = groupRepository;
        _eventService = eventService;
        _itemSendAccessReconciler = itemSendAccessReconciler;
    }

    public async Task DeleteGroupAsync(Guid organizationId, Guid id)
    {
        var group = await GroupRepositoryDeleteGroupAsync(organizationId, id);
        await _eventService.LogGroupEventAsync(group, EventType.Group_Deleted);
    }

    public async Task DeleteGroupAsync(Guid organizationId, Guid id, EventSystemUser eventSystemUser)
    {
        var group = await GroupRepositoryDeleteGroupAsync(organizationId, id);
        await _eventService.LogGroupEventAsync(group, EventType.Group_Deleted, eventSystemUser);
    }

    public async Task DeleteAsync(Group group)
    {
        var memberIds = await _groupRepository.GetManyUserIdsByIdAsync(group.Id);
        await _groupRepository.DeleteAsync(group);
        await _eventService.LogGroupEventAsync(group, EventType.Group_Deleted);
        await _itemSendAccessReconciler.ReconcileForOrganizationUsersAsync(memberIds);
    }

    public async Task DeleteManyAsync(ICollection<Group> groups)
    {
        var memberIds = new List<Guid>();
        foreach (var group in groups)
        {
            memberIds.AddRange(await _groupRepository.GetManyUserIdsByIdAsync(group.Id));
        }

        await _eventService.LogGroupEventsAsync(
            groups.Select(g =>
                (g, EventType.Group_Deleted, (EventSystemUser?)null, (DateTime?)DateTime.UtcNow)
            ));

        await _groupRepository.DeleteManyAsync(
            groups.Select(g => g.Id)
            );
        await _itemSendAccessReconciler.ReconcileForOrganizationUsersAsync(memberIds);
    }

    private async Task<Group> GroupRepositoryDeleteGroupAsync(Guid organizationId, Guid id)
    {
        var group = await _groupRepository.GetByIdAsync(id);
        if (group == null || group.OrganizationId != organizationId)
        {
            throw new NotFoundException("Group not found.");
        }

        var memberIds = await _groupRepository.GetManyUserIdsByIdAsync(group.Id);
        await _groupRepository.DeleteAsync(group);
        await _itemSendAccessReconciler.ReconcileForOrganizationUsersAsync(memberIds);

        return group;
    }
}
