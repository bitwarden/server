using Bit.Api.AdminConsole.Authorization.Collections;
using Bit.Core.AdminConsole.AbilitiesCache;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.AdminConsole.Utilities.v2;
using Bit.Core.AdminConsole.Utilities.v2.Results;
using Bit.Core.Context;
using Bit.Core.Models.Data;
using Bit.Core.Repositories;

namespace Bit.Api.AdminConsole.Authorization.Groups;

public class GroupsAuthorizationService(
    ICurrentContext currentContext,
    IGroupRepository groupRepository,
    IOrganizationUserRepository organizationUserRepository,
    IOrganizationAbilityCacheService organizationAbilityCacheService,
    ICollectionAuthorizationService collectionAuthorizationService) : IGroupsAuthorizationService
{
    public async Task<Error?> AuthorizeCreateAsync(Guid organizationId, IReadOnlyCollection<Guid> postedCollectionIds)
    {
        if (!await currentContext.ManageGroups(organizationId))
        {
            return new GroupSaveNotAuthorized();
        }

        var authorizedCollectionIds =
            await collectionAuthorizationService.AuthorizeModifyGroupAccessAsync(organizationId, postedCollectionIds);

        return postedCollectionIds.All(authorizedCollectionIds.Contains) ? null : new GroupSaveNotAuthorized();
    }

    public async Task<CommandResult<List<CollectionAccessSelection>>> AuthorizeUpdateAsync(
        Guid organizationId,
        Group group,
        IReadOnlyCollection<CollectionAccessSelection> postedCollections,
        IReadOnlyCollection<Guid> postedUserIds)
    {
        if (group.OrganizationId != organizationId || !await currentContext.ManageGroups(organizationId))
        {
            return new GroupSaveNotAuthorized();
        }

        if (await IsAddingSelfWithoutPermissionAsync(group, postedUserIds))
        {
            return new CannotAddSelfToGroup();
        }

        var (_, currentCollections) = await groupRepository.GetByIdWithCollectionsAsync(group.Id);

        var collectionIds = postedCollections.Concat(currentCollections).Select(c => c.Id).Distinct().ToList();
        var authorizedCollectionIds =
            await collectionAuthorizationService.AuthorizeModifyGroupAccessAsync(organizationId, collectionIds);

        if (postedCollections.Any(c => !authorizedCollectionIds.Contains(c.Id)))
        {
            return new GroupSaveNotAuthorized();
        }

        return postedCollections
            .Concat(currentCollections.Where(c => !authorizedCollectionIds.Contains(c.Id)))
            .ToList();
    }

    /// <summary>
    /// Callers cannot add themselves to a group unless admins can access all collections.
    /// </summary>
    private async Task<bool> IsAddingSelfWithoutPermissionAsync(Group group, IReadOnlyCollection<Guid> postedUserIds)
    {
        var organizationAbility =
            await organizationAbilityCacheService.GetOrganizationAbilityAsync(group.OrganizationId);
        if (organizationAbility is { AllowAdminAccessToAllCollectionItems: true } || !currentContext.UserId.HasValue)
        {
            return false;
        }

        // Null for a provider user who is not a member of the organization.
        var callerOrganizationUser =
            await organizationUserRepository.GetByOrganizationAsync(group.OrganizationId, currentContext.UserId.Value);
        if (callerOrganizationUser is null || !postedUserIds.Contains(callerOrganizationUser.Id))
        {
            return false;
        }

        var currentUserIds = await groupRepository.GetManyUserIdsByIdAsync(group.Id);
        return !currentUserIds.Contains(callerOrganizationUser.Id);
    }
}
