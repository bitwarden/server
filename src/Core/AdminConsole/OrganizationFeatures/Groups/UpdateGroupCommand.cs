#nullable enable

using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.OrganizationFeatures.Groups.Interfaces;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.Models.Data;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Core.Tools.SendFeatures.Services.Interfaces;

namespace Bit.Core.AdminConsole.OrganizationFeatures.Groups;

public class UpdateGroupCommand : IUpdateGroupCommand
{
    private readonly IEventService _eventService;
    private readonly IGroupRepository _groupRepository;
    private readonly IOrganizationUserRepository _organizationUserRepository;
    private readonly IGroupCollectionAccessValidator _groupCollectionAccessValidator;
    private readonly IGroupMemberAccessValidator _groupMemberAccessValidator;
    private readonly TimeProvider _timeProvider;
    private readonly IItemSendAccessReconciler _itemSendAccessReconciler;

    public UpdateGroupCommand(
        IEventService eventService,
        IGroupRepository groupRepository,
        IOrganizationUserRepository organizationUserRepository,
        IGroupCollectionAccessValidator groupCollectionAccessValidator,
        IGroupMemberAccessValidator groupMemberAccessValidator,
        TimeProvider timeProvider,
        IItemSendAccessReconciler itemSendAccessReconciler)
    {
        _eventService = eventService;
        _groupRepository = groupRepository;
        _organizationUserRepository = organizationUserRepository;
        _groupCollectionAccessValidator = groupCollectionAccessValidator;
        _groupMemberAccessValidator = groupMemberAccessValidator;
        _timeProvider = timeProvider;
        _itemSendAccessReconciler = itemSendAccessReconciler;
    }

    public async Task UpdateGroupAsync(Group group, Organization organization,
        ICollection<CollectionAccessSelection>? collections = null,
        IEnumerable<Guid>? userIds = null)
    {
        await ValidateAsync(organization, group, collections, userIds);

        // Members before the change are the only users whose item Sends can lose access.
        var previousMemberIds = await _groupRepository.GetManyUserIdsByIdAsync(group.Id);
        await SaveGroupWithCollectionsAsync(group, collections);

        if (userIds != null)
        {
            await SaveGroupUsersAsync(group, userIds);
        }

        await _itemSendAccessReconciler.ReconcileForOrganizationUsersAsync(previousMemberIds);
        await _eventService.LogGroupEventAsync(group, Core.Enums.EventType.Group_Updated);
    }

    public async Task UpdateGroupAsync(Group group, Organization organization, EventSystemUser systemUser,
        ICollection<CollectionAccessSelection>? collections = null,
        IEnumerable<Guid>? userIds = null)
    {
        await ValidateAsync(organization, group, collections, userIds);

        // Members before the change are the only users whose item Sends can lose access.
        var previousMemberIds = await _groupRepository.GetManyUserIdsByIdAsync(group.Id);
        await SaveGroupWithCollectionsAsync(group, collections);

        if (userIds != null)
        {
            await SaveGroupUsersAsync(group, userIds, systemUser);
        }

        await _itemSendAccessReconciler.ReconcileForOrganizationUsersAsync(previousMemberIds);
        await _eventService.LogGroupEventAsync(group, Core.Enums.EventType.Group_Updated, systemUser);
    }

    private async Task SaveGroupWithCollectionsAsync(Group group, IEnumerable<CollectionAccessSelection>? collections = null)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        group.RevisionDate = now;

        if (collections == null)
        {
            await _groupRepository.ReplaceAsync(group);
        }
        else
        {
            await _groupRepository.ReplaceAsync(group, collections);
        }
    }

    private async Task SaveGroupUsersAsync(Group group, IEnumerable<Guid> userIds, EventSystemUser? systemUser = null)
    {
        var newUserIds = userIds as Guid[] ?? userIds.ToArray();
        var originalUserIds = await _groupRepository.GetManyUserIdsByIdAsync(group.Id);

        await _groupRepository.UpdateUsersAsync(group.Id, newUserIds, group.RevisionDate);

        // We only want to create events OrganizationUserEvents for those that were actually modified.
        // HashSet.SymmetricExceptWith is a convenient method of finding the difference between lists
        var changedUserIds = new HashSet<Guid>(originalUserIds);
        changedUserIds.SymmetricExceptWith(newUserIds);

        // Fetch all changed users for logging the event
        var users = await _organizationUserRepository.GetManyAsync(changedUserIds);
        var eventDate = group.RevisionDate;

        if (systemUser.HasValue)
        {
            await _eventService.LogOrganizationUserEventsAsync(users.Select(u =>
                (u, EventType.OrganizationUser_UpdatedGroups, systemUser.Value, (DateTime?)eventDate)));
        }
        else
        {
            await _eventService.LogOrganizationUserEventsAsync(users.Select(u =>
                (u, EventType.OrganizationUser_UpdatedGroups, (DateTime?)eventDate)));
        }
    }

    private async Task ValidateAsync(Organization organization, Group group, ICollection<CollectionAccessSelection>? collectionAccess,
        IEnumerable<Guid>? memberAccess)
    {
        // Avoid multiple enumeration
        memberAccess = memberAccess?.ToList();

        if (organization == null || organization.Id != group.OrganizationId)
        {
            throw new NotFoundException();
        }

        if (!organization.UseGroups)
        {
            throw new BadRequestException("This organization cannot use groups.");
        }

        var originalGroup = await _groupRepository.GetByIdAsync(group.Id);
        if (originalGroup == null || originalGroup.OrganizationId != group.OrganizationId)
        {
            throw new NotFoundException();
        }

        if (collectionAccess?.Any() == true)
        {
            var error = await _groupCollectionAccessValidator.ValidateAsync(originalGroup.OrganizationId, collectionAccess);
            if (error is not null)
            {
                throw error.ToException();
            }
        }

        if (memberAccess?.Any() == true)
        {
            var memberIds = memberAccess.ToList();
            var members = await _organizationUserRepository.GetManyAsync(memberIds);
            var error = _groupMemberAccessValidator.Validate(originalGroup.OrganizationId, memberIds, members);
            if (error is not null)
            {
                throw error.ToException();
            }
        }

        var invalidAssociations = collectionAccess?.Where(cas => cas.Manage && (cas.ReadOnly || cas.HidePasswords));
        if (invalidAssociations?.Any() ?? false)
        {
            throw new BadRequestException("The Manage property is mutually exclusive and cannot be true while the ReadOnly or HidePasswords properties are also true.");
        }
    }
}
