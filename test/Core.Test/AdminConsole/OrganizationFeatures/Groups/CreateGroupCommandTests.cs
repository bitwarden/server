using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.OrganizationFeatures.Groups;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.Models.Data;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Core.Test.AutoFixture.OrganizationFixtures;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;

namespace Bit.Core.Test.AdminConsole.OrganizationFeatures.Groups;

[SutProviderCustomize]
public class CreateGroupCommandTests
{
    private static readonly DateTime _expectedTimestamp = DateTime.UtcNow.AddYears(1);

    [Theory, OrganizationCustomize(UseGroups = true), BitAutoData]
    public async Task CreateGroup_Success(Organization organization, Group group)
    {
        var sutProvider = SetupSutProvider();

        await sutProvider.Sut.CreateGroupAsync(group, organization);

        await sutProvider.GetDependency<IGroupRepository>().Received(1).CreateAsync(group);
        await sutProvider.GetDependency<IEventService>().Received(1).LogGroupEventAsync(group, Enums.EventType.Group_Created);
        Assert.Equal(_expectedTimestamp, group.CreationDate);
        Assert.Equal(_expectedTimestamp, group.RevisionDate);
    }

    [Theory, OrganizationCustomize(UseGroups = true), BitAutoData]
    public async Task CreateGroup_WithCollections_Success(Organization organization, Group group, List<CollectionAccessSelection> collections)
    {
        var sutProvider = SetupSutProvider();

        // Arrange list of collections to make sure Manage is mutually exclusive
        for (var i = 0; i < collections.Count; i++)
        {
            var cas = collections[i];
            cas.Manage = i != collections.Count - 1;
            cas.HidePasswords = i == collections.Count - 1;
            cas.ReadOnly = i == collections.Count - 1;
        }

        await sutProvider.Sut.CreateGroupAsync(group, organization, collections);

        await sutProvider.GetDependency<IGroupRepository>().Received(1).CreateAsync(group, collections);
        await sutProvider.GetDependency<IEventService>().Received(1).LogGroupEventAsync(group, Enums.EventType.Group_Created);
        Assert.Equal(_expectedTimestamp, group.CreationDate);
        Assert.Equal(_expectedTimestamp, group.RevisionDate);
    }

    [Theory, OrganizationCustomize(UseGroups = true), BitAutoData]
    public async Task CreateGroup_WithEventSystemUser_Success(Organization organization, Group group, EventSystemUser eventSystemUser)
    {
        var sutProvider = SetupSutProvider();

        await sutProvider.Sut.CreateGroupAsync(group, organization, eventSystemUser);

        await sutProvider.GetDependency<IGroupRepository>().Received(1).CreateAsync(group);
        await sutProvider.GetDependency<IEventService>().Received(1).LogGroupEventAsync(group, Enums.EventType.Group_Created, eventSystemUser);
        Assert.Equal(_expectedTimestamp, group.CreationDate);
        Assert.Equal(_expectedTimestamp, group.RevisionDate);
    }

    [Theory, OrganizationCustomize(UseGroups = true), BitAutoData]
    public async Task CreateGroup_WithNullOrganization_Throws(Group group, EventSystemUser eventSystemUser)
    {
        var sutProvider = SetupSutProvider();

        var exception = await Assert.ThrowsAsync<BadRequestException>(async () => await sutProvider.Sut.CreateGroupAsync(group, null, eventSystemUser));

        Assert.Contains("Organization not found", exception.Message);

        await sutProvider.GetDependency<IGroupRepository>().DidNotReceiveWithAnyArgs().CreateAsync(default);
        await sutProvider.GetDependency<IEventService>().DidNotReceiveWithAnyArgs().LogGroupEventAsync(default, default, default);
    }

    [Theory, OrganizationCustomize(UseGroups = false), BitAutoData]
    public async Task CreateGroup_WithUseGroupsAsFalse_Throws(Organization organization, Group group, EventSystemUser eventSystemUser)
    {
        var sutProvider = SetupSutProvider();

        var exception = await Assert.ThrowsAsync<BadRequestException>(async () => await sutProvider.Sut.CreateGroupAsync(group, organization, eventSystemUser));

        Assert.Contains("This organization cannot use groups", exception.Message);

        await sutProvider.GetDependency<IGroupRepository>().DidNotReceiveWithAnyArgs().CreateAsync(default);
        await sutProvider.GetDependency<IEventService>().DidNotReceiveWithAnyArgs().LogGroupEventAsync(default, default, default);
    }

    [Theory, OrganizationCustomize(UseGroups = true), BitAutoData]
    public async Task CreateGroup_WithCollections_ValidatesCollectionAccess(
        Organization organization, Group group, List<CollectionAccessSelection> collections)
    {
        var sutProvider = SetupSutProvider();
        SetAccessToNonManage(collections);

        await sutProvider.Sut.CreateGroupAsync(group, organization, collections);

        await sutProvider.GetDependency<IGroupCollectionAccessValidator>().Received(1)
            .ValidateAsync(group.OrganizationId, collections);
    }

    [Theory, OrganizationCustomize(UseGroups = true), BitAutoData]
    public async Task CreateGroup_WithEventSystemUser_WithCollections_ValidatesCollectionAccess(
        Organization organization, Group group, EventSystemUser eventSystemUser,
        List<CollectionAccessSelection> collections)
    {
        var sutProvider = SetupSutProvider();
        SetAccessToNonManage(collections);

        await sutProvider.Sut.CreateGroupAsync(group, organization, eventSystemUser, collections);

        await sutProvider.GetDependency<IGroupCollectionAccessValidator>().Received(1)
            .ValidateAsync(group.OrganizationId, collections);
    }

    [Theory, OrganizationCustomize(UseGroups = true), BitAutoData]
    public async Task CreateGroup_WithoutCollections_DoesNotValidateCollectionAccess(
        Organization organization, Group group)
    {
        var sutProvider = SetupSutProvider();

        await sutProvider.Sut.CreateGroupAsync(group, organization);

        await sutProvider.GetDependency<IGroupCollectionAccessValidator>().DidNotReceiveWithAnyArgs()
            .ValidateAsync(default, default);
    }

    [Theory, OrganizationCustomize(UseGroups = true), BitAutoData]
    public async Task CreateGroup_WithInvalidCollectionAccess_Throws(
        Organization organization, Group group, List<CollectionAccessSelection> collections)
    {
        var sutProvider = SetupSutProvider();
        ArrangeInvalidCollectionAccess(sutProvider);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.CreateGroupAsync(group, organization, collections));
        Assert.Contains("You cannot modify group access for collections with the type as DefaultUserCollection.", exception.Message);

        await sutProvider.GetDependency<IGroupRepository>().DidNotReceiveWithAnyArgs().CreateAsync(default, default);
        await sutProvider.GetDependency<IEventService>().DidNotReceiveWithAnyArgs().LogGroupEventAsync(default, default, default);
    }

    [Theory, OrganizationCustomize(UseGroups = true), BitAutoData]
    public async Task CreateGroup_WithEventSystemUser_WithInvalidCollectionAccess_Throws(
        Organization organization, Group group, EventSystemUser eventSystemUser,
        List<CollectionAccessSelection> collections)
    {
        var sutProvider = SetupSutProvider();
        ArrangeInvalidCollectionAccess(sutProvider);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.CreateGroupAsync(group, organization, eventSystemUser, collections));
        Assert.Contains("You cannot modify group access for collections with the type as DefaultUserCollection.", exception.Message);

        await sutProvider.GetDependency<IGroupRepository>().DidNotReceiveWithAnyArgs().CreateAsync(default, default);
        await sutProvider.GetDependency<IEventService>().DidNotReceiveWithAnyArgs().LogGroupEventAsync(default, default, default);
    }

    [Theory, OrganizationCustomize(UseGroups = true), BitAutoData]
    public async Task CreateGroup_WithCollectionNotFound_Throws(
        Organization organization, Group group, List<CollectionAccessSelection> collections)
    {
        var sutProvider = SetupSutProvider();
        sutProvider.GetDependency<IGroupCollectionAccessValidator>()
            .ValidateAsync(Arg.Any<Guid>(), Arg.Any<ICollection<CollectionAccessSelection>>())
            .Returns(new CollectionNotFound());

        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.CreateGroupAsync(group, organization, collections));

        await sutProvider.GetDependency<IGroupRepository>().DidNotReceiveWithAnyArgs().CreateAsync(default, default);
        await sutProvider.GetDependency<IEventService>().DidNotReceiveWithAnyArgs().LogGroupEventAsync(default, default, default);
    }

    [Theory, OrganizationCustomize(UseGroups = true), BitAutoData]
    public async Task CreateGroup_WithUsers_AddsMembersAndLogsEvents(
        Organization organization, Group group, List<Guid> users)
    {
        var sutProvider = SetupSutProvider();
        var members = users
            .Select(id => new OrganizationUser { Id = id, OrganizationId = group.OrganizationId })
            .ToList();
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetManyAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(members);

        await sutProvider.Sut.CreateGroupAsync(group, organization, null, users);

        await sutProvider.GetDependency<IOrganizationUserRepository>().Received(1)
            .GetManyAsync(Arg.Any<IEnumerable<Guid>>());
        sutProvider.GetDependency<IGroupMemberAccessValidator>().Received(1)
            .Validate(group.OrganizationId, Arg.Is<ICollection<Guid>>(ids => ids.SequenceEqual(users)), members);
        await sutProvider.GetDependency<IGroupRepository>().Received(1)
            .UpdateUsersAsync(group.Id, Arg.Is<IEnumerable<Guid>>(ids => ids.SequenceEqual(users)), _expectedTimestamp);
        await sutProvider.GetDependency<IEventService>().Received(1)
            .LogOrganizationUserEventsAsync(Arg.Is<IEnumerable<(OrganizationUser, EventType, DateTime?)>>(events =>
                events.Select(e => e.Item1).SequenceEqual(members)));
    }

    [Theory, OrganizationCustomize(UseGroups = true), BitAutoData]
    public async Task CreateGroup_WithMemberNotFound_Throws(
        Organization organization, Group group, List<Guid> users)
    {
        var sutProvider = SetupSutProvider();
        ArrangeMemberNotFound(sutProvider);

        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.CreateGroupAsync(group, organization, null, users));

        await sutProvider.GetDependency<IGroupRepository>().DidNotReceiveWithAnyArgs().CreateAsync(default);
        await sutProvider.GetDependency<IGroupRepository>().DidNotReceiveWithAnyArgs().UpdateUsersAsync(default, default, default);
        await sutProvider.GetDependency<IEventService>().DidNotReceiveWithAnyArgs()
            .LogOrganizationUserEventsAsync(default(IEnumerable<(OrganizationUser, EventType, DateTime?)>));
    }

    [Theory, OrganizationCustomize(UseGroups = true), BitAutoData]
    public async Task CreateGroup_WithEventSystemUser_WithMemberNotFound_Throws(
        Organization organization, Group group, EventSystemUser eventSystemUser, List<Guid> users)
    {
        var sutProvider = SetupSutProvider();
        ArrangeMemberNotFound(sutProvider);

        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.CreateGroupAsync(group, organization, eventSystemUser, null, users));

        await sutProvider.GetDependency<IGroupRepository>().DidNotReceiveWithAnyArgs().CreateAsync(default);
        await sutProvider.GetDependency<IGroupRepository>().DidNotReceiveWithAnyArgs().UpdateUsersAsync(default, default, default);
        await sutProvider.GetDependency<IEventService>().DidNotReceiveWithAnyArgs()
            .LogOrganizationUserEventsAsync(default(IEnumerable<(OrganizationUser, EventType, EventSystemUser, DateTime?)>));
    }

    private static void SetAccessToNonManage(IEnumerable<CollectionAccessSelection> collections)
    {
        foreach (var cas in collections)
        {
            cas.Manage = false;
        }
    }

    private static void ArrangeInvalidCollectionAccess(SutProvider<CreateGroupCommand> sutProvider)
    {
        sutProvider.GetDependency<IGroupCollectionAccessValidator>()
            .ValidateAsync(Arg.Any<Guid>(), Arg.Any<ICollection<CollectionAccessSelection>>())
            .Returns(new CannotModifyDefaultUserCollection());
    }

    private static void ArrangeMemberNotFound(SutProvider<CreateGroupCommand> sutProvider)
    {
        sutProvider.GetDependency<IGroupMemberAccessValidator>()
            .Validate(Arg.Any<Guid>(), Arg.Any<ICollection<Guid>>(), Arg.Any<ICollection<OrganizationUser>>())
            .Returns(new MemberNotFound());
    }

    private static SutProvider<CreateGroupCommand> SetupSutProvider()
    {
        var sutProvider = new SutProvider<CreateGroupCommand>()
            .WithFakeTimeProvider()
            .Create();
        sutProvider.GetDependency<FakeTimeProvider>().SetUtcNow(_expectedTimestamp);
        return sutProvider;
    }
}
