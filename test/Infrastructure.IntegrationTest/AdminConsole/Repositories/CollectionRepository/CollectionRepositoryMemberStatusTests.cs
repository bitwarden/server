using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Entities;
using Bit.Core.Models.Data;
using Bit.Core.Repositories;
using Xunit;

namespace Bit.Infrastructure.IntegrationTest.AdminConsole.Repositories.CollectionRepository;

/// <summary>
/// Covers that the collection permission reads only grant permissions to a confirmed member of an enabled organization.
/// </summary>
public class CollectionRepositoryMemberStatusTests
{
    [Theory, DatabaseData]
    public async Task CollectionPermissionReads_AcceptedAndRevokedMembers_ReturnNoPermissions(
        IUserRepository userRepository,
        IOrganizationRepository organizationRepository,
        IOrganizationUserRepository organizationUserRepository,
        IGroupRepository groupRepository,
        ICollectionRepository collectionRepository)
    {
        // Arrange
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var acceptedUser = await userRepository.CreateTestUserAsync("accepted");
        var revokedUser = await userRepository.CreateTestUserAsync("revoked");
        var acceptedOrgUser = await organizationUserRepository.CreateAcceptedTestOrganizationUserAsync(
            organization,
            acceptedUser);
        var revokedOrgUser = await organizationUserRepository.CreateRevokedTestOrganizationUserAsync(
            organization,
            revokedUser);
        var (directCollection, groupCollection) = await CreateManagedCollectionsAsync(
            groupRepository,
            collectionRepository,
            organization,
            [acceptedOrgUser, revokedOrgUser]);

        // Act & Assert
        await AssertNoPermissionsAsync(collectionRepository, acceptedUser, directCollection);
        await AssertNoPermissionsAsync(collectionRepository, acceptedUser, groupCollection);
        await AssertNoPermissionsAsync(collectionRepository, revokedUser, directCollection);
        await AssertNoPermissionsAsync(collectionRepository, revokedUser, groupCollection);
    }

    [Theory, DatabaseData]
    public async Task CollectionPermissionReads_ConfirmedMemberOfDisabledOrganization_ReturnNoPermissions(
        IUserRepository userRepository,
        IOrganizationRepository organizationRepository,
        IOrganizationUserRepository organizationUserRepository,
        IGroupRepository groupRepository,
        ICollectionRepository collectionRepository)
    {
        // Arrange
        var user = await userRepository.CreateTestUserAsync();
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        organization.Enabled = false;
        await organizationRepository.ReplaceAsync(organization);
        var orgUser = await organizationUserRepository.CreateConfirmedTestOrganizationUserAsync(organization, user);
        var (directCollection, groupCollection) = await CreateManagedCollectionsAsync(
            groupRepository,
            collectionRepository,
            organization,
            [orgUser]);

        // Act & Assert
        await AssertNoPermissionsAsync(collectionRepository, user, directCollection);
        await AssertNoPermissionsAsync(collectionRepository, user, groupCollection);
    }

    /// <summary>
    /// Creates one collection the members manage directly and one they manage through a group.
    /// </summary>
    private static async Task<(Collection Direct, Collection Group)> CreateManagedCollectionsAsync(
        IGroupRepository groupRepository,
        ICollectionRepository collectionRepository,
        Organization organization,
        IReadOnlyCollection<OrganizationUser> orgUsers)
    {
        var group = await groupRepository.CreateTestGroupAsync(organization, "manage");
        await groupRepository.UpdateUsersAsync(group.Id, orgUsers.Select(ou => ou.Id), DateTime.UtcNow);

        var directCollection = new Collection { Name = $"test {Guid.NewGuid()}", OrganizationId = organization.Id };
        await collectionRepository.CreateAsync(directCollection,
            groups: [],
            users: orgUsers
                .Select(ou => new CollectionAccessSelection
                {
                    Id = ou.Id,
                    ReadOnly = false,
                    HidePasswords = false,
                    Manage = true
                })
                .ToList());

        var groupCollection = new Collection { Name = $"test {Guid.NewGuid()}", OrganizationId = organization.Id };
        await collectionRepository.CreateAsync(groupCollection,
            groups:
            [
                new CollectionAccessSelection { Id = group.Id, ReadOnly = false, HidePasswords = false, Manage = true }
            ],
            users: []);

        return (directCollection, groupCollection);
    }

    private static async Task AssertNoPermissionsAsync(
        ICollectionRepository collectionRepository,
        User user,
        Collection collection)
    {
        var byId = await collectionRepository.GetByIdWithPermissionsAsync(collection.Id, user.Id, false);
        Assert.NotNull(byId);
        AssertNoPermissions(byId);

        var byManyIds =
            await collectionRepository.GetManyByIdsWithPermissionsAsync(
                collection.OrganizationId,
                [collection.Id],
                user.Id,
                false);
        AssertNoPermissions(Assert.Single(byManyIds, c => c.Id == collection.Id));

        var shared = await collectionRepository.GetManySharedByOrganizationIdWithPermissionsAsync(
            collection.OrganizationId,
            user.Id,
            false);
        AssertNoPermissions(Assert.Single(shared, c => c.Id == collection.Id));
    }

    private static void AssertNoPermissions(CollectionAdminDetails actual)
    {
        Assert.False(actual.Assigned);
        Assert.False(actual.Manage);
        Assert.False(actual.ReadOnly);
        Assert.False(actual.HidePasswords);
    }
}
