using Bit.Api.AdminConsole.Authorization.Collections;
using Bit.Api.AdminConsole.Authorization.Groups;
using Bit.Core.AdminConsole.AbilitiesCache;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Context;
using Bit.Core.Models.Data;
using Bit.Core.Models.Data.Organizations;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using Xunit;

namespace Bit.Api.Test.AdminConsole.Authorization;

/// <summary>
/// Covers what the endpoint tests cannot reach, because the controller or its role attribute rejects the request first.
/// GroupsControllerCollectionAccessTests in Api.IntegrationTest covers the rest.
/// </summary>
[SutProviderCustomize]
public class GroupsAuthorizationServiceTests
{
    [Theory, BitAutoData]
    public async Task AuthorizeCreateAsync_WhenCallerCannotManageGroups_ReturnsNotAuthorized(
        SutProvider<GroupsAuthorizationService> sutProvider, Guid organizationId)
    {
        sutProvider.GetDependency<ICurrentContext>().ManageGroups(organizationId).Returns(false);

        var error = await sutProvider.Sut.AuthorizeCreateAsync(organizationId, []);

        Assert.IsType<GroupSaveNotAuthorized>(error);
    }

    [Theory, BitAutoData]
    public async Task AuthorizeUpdateAsync_WhenCallerCannotManageGroups_ReturnsNotAuthorized(
        SutProvider<GroupsAuthorizationService> sutProvider, Group group)
    {
        sutProvider.GetDependency<ICurrentContext>().ManageGroups(group.OrganizationId).Returns(false);

        var result = await sutProvider.Sut.AuthorizeUpdateAsync(group.OrganizationId, group, [], []);

        Assert.IsType<GroupSaveNotAuthorized>(result.AsError);
    }

    [Theory, BitAutoData]
    public async Task AuthorizeUpdateAsync_WhenGroupBelongsToAnotherOrganization_ReturnsNotAuthorized(
        SutProvider<GroupsAuthorizationService> sutProvider, Group group, Guid organizationId)
    {
        sutProvider.GetDependency<ICurrentContext>().ManageGroups(Arg.Any<Guid>()).Returns(true);

        var result = await sutProvider.Sut.AuthorizeUpdateAsync(organizationId, group, [], []);

        Assert.IsType<GroupSaveNotAuthorized>(result.AsError);
    }

    [Theory, BitAutoData]
    public async Task AuthorizeUpdateAsync_ReturnsPostedAccessAndCurrentAccessTheCallerCannotChange(
        SutProvider<GroupsAuthorizationService> sutProvider, Group group,
        Guid editedId, Guid removedId, Guid readonlyId)
    {
        var posted = new CollectionAccessSelection { Id = editedId, Manage = true };
        var readonlyAccess = new CollectionAccessSelection { Id = readonlyId, HidePasswords = true };
        List<CollectionAccessSelection> current =
            [new() { Id = editedId, ReadOnly = true }, new() { Id = removedId }, readonlyAccess];

        sutProvider.GetDependency<ICurrentContext>().ManageGroups(group.OrganizationId).Returns(true);
        sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .GetOrganizationAbilityAsync(group.OrganizationId)
            .Returns(new OrganizationAbility { AllowAdminAccessToAllCollectionItems = true });
        sutProvider.GetDependency<IGroupRepository>().GetByIdWithCollectionsAsync(group.Id)
            .Returns(new Tuple<Group?, ICollection<CollectionAccessSelection>>(group, current));
        sutProvider.GetDependency<ICollectionAuthorizationService>()
            .AuthorizeModifyGroupAccessAsync(group.OrganizationId, Arg.Any<IReadOnlyCollection<Guid>>())
            .Returns(new HashSet<Guid> { editedId, removedId });

        var result = await sutProvider.Sut.AuthorizeUpdateAsync(group.OrganizationId, group, [posted], []);

        Assert.Equal([posted, readonlyAccess], result.AsSuccess);
    }
}
