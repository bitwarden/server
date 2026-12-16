using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Models;
using Bit.Core.Models.Data;
using Bit.Core.Platform.Push;
using Bit.Core.Repositories;
using Bit.Services.Pam.Services;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Bit.Services.Pam.Test.Services;

[SutProviderCustomize]
public class RuleMemberSyncNotifierTests
{
    private static readonly Guid _organizationId = Guid.NewGuid();

    [Theory, BitAutoData]
    public async Task NotifyCollectionMembersAsync_PushesASyncVaultToEachUserAssignedDirectly(
        SutProvider<RuleMemberSyncNotifier> sutProvider, Guid collectionId, Guid userA, Guid userB)
    {
        var memberA = Member(userA);
        var memberB = Member(userB);
        SetupCollection(sutProvider, collectionId, users: [memberA, memberB]);
        SetupOrganizationUsers(sutProvider, memberA, memberB);

        await sutProvider.Sut.NotifyCollectionMembersAsync(_organizationId, [collectionId]);

        await AssertPushed(sutProvider, userA);
        await AssertPushed(sutProvider, userB);
        await sutProvider.GetDependency<IPushNotificationService>().Received(2)
            .PushAsync(Arg.Any<PushNotification<UserPushNotification>>());
    }

    [Theory, BitAutoData]
    public async Task NotifyCollectionMembersAsync_ReachesUsersThroughAGroup(
        SutProvider<RuleMemberSyncNotifier> sutProvider, Guid collectionId, Guid groupId, Guid userInGroup)
    {
        var member = Member(userInGroup);
        SetupCollection(sutProvider, collectionId, groups: [groupId]);
        sutProvider.GetDependency<IGroupRepository>().GetManyUserIdsByIdAsync(groupId)
            .Returns(new List<Guid> { member.Id });
        SetupOrganizationUsers(sutProvider, member);

        await sutProvider.Sut.NotifyCollectionMembersAsync(_organizationId, [collectionId]);

        await AssertPushed(sutProvider, userInGroup);
    }

    // A user reached by several collections, a group and a direct assignment is notified once.
    [Theory, BitAutoData]
    public async Task NotifyCollectionMembersAsync_NotifiesAUserReachedSeveralWaysOnce(
        SutProvider<RuleMemberSyncNotifier> sutProvider, Guid collectionA, Guid collectionB, Guid groupId, Guid userId)
    {
        var member = Member(userId);
        SetupCollection(sutProvider, collectionA, users: [member], groups: [groupId]);
        SetupCollection(sutProvider, collectionB, users: [member], groups: [groupId]);
        sutProvider.GetDependency<IGroupRepository>().GetManyUserIdsByIdAsync(groupId)
            .Returns(new List<Guid> { member.Id });
        SetupOrganizationUsers(sutProvider, member);

        await sutProvider.Sut.NotifyCollectionMembersAsync(_organizationId, [collectionA, collectionB]);

        await sutProvider.GetDependency<IPushNotificationService>().Received(1)
            .PushAsync(Arg.Any<PushNotification<UserPushNotification>>());
        await sutProvider.GetDependency<IGroupRepository>().Received(1).GetManyUserIdsByIdAsync(groupId);
    }

    // The revision date bump reaches confirmed members only, so a push to anyone else would find nothing to sync.
    [Theory]
    [BitAutoData(OrganizationUserStatusType.Invited)]
    [BitAutoData(OrganizationUserStatusType.Accepted)]
    [BitAutoData(OrganizationUserStatusType.Revoked)]
    public async Task NotifyCollectionMembersAsync_SkipsUsersWhoAreNotConfirmed(
        OrganizationUserStatusType status, SutProvider<RuleMemberSyncNotifier> sutProvider, Guid collectionId,
        Guid userId)
    {
        var member = Member(userId, status);
        SetupCollection(sutProvider, collectionId, users: [member]);
        SetupOrganizationUsers(sutProvider, member);

        await sutProvider.Sut.NotifyCollectionMembersAsync(_organizationId, [collectionId]);

        await sutProvider.GetDependency<IPushNotificationService>().DidNotReceiveWithAnyArgs()
            .PushAsync(Arg.Any<PushNotification<UserPushNotification>>());
    }

    [Theory, BitAutoData]
    public async Task NotifyCollectionMembersAsync_SkipsAnOrganizationUserWithoutAnAccount(
        SutProvider<RuleMemberSyncNotifier> sutProvider, Guid collectionId)
    {
        var member = Member(null);
        SetupCollection(sutProvider, collectionId, users: [member]);
        SetupOrganizationUsers(sutProvider, member);

        await sutProvider.Sut.NotifyCollectionMembersAsync(_organizationId, [collectionId]);

        await sutProvider.GetDependency<IPushNotificationService>().DidNotReceiveWithAnyArgs()
            .PushAsync(Arg.Any<PushNotification<UserPushNotification>>());
    }

    [Theory, BitAutoData]
    public async Task NotifyCollectionMembersAsync_IgnoresACollectionOfAnotherOrganization(
        SutProvider<RuleMemberSyncNotifier> sutProvider, Guid collectionId, Guid userId)
    {
        var member = Member(userId);
        SetupCollection(sutProvider, collectionId, users: [member], organizationId: Guid.NewGuid());
        SetupOrganizationUsers(sutProvider, member);

        await sutProvider.Sut.NotifyCollectionMembersAsync(_organizationId, [collectionId]);

        await sutProvider.GetDependency<IPushNotificationService>().DidNotReceiveWithAnyArgs()
            .PushAsync(Arg.Any<PushNotification<UserPushNotification>>());
    }

    // A collection deleted since the rule change has no members left to tell, and no access to read.
    [Theory, BitAutoData]
    public async Task NotifyCollectionMembersAsync_SkipsACollectionThatNoLongerExists(
        SutProvider<RuleMemberSyncNotifier> sutProvider, Guid missingCollectionId, Guid existingCollectionId,
        Guid userId)
    {
        var member = Member(userId);
        sutProvider.GetDependency<ICollectionRepository>().GetByIdWithAccessAsync(missingCollectionId)
            .Returns(Tuple.Create<Collection?, CollectionAccessDetails>(null, null!));
        SetupCollection(sutProvider, existingCollectionId, users: [member]);
        SetupOrganizationUsers(sutProvider, member);

        await sutProvider.Sut.NotifyCollectionMembersAsync(
            _organizationId, [missingCollectionId, existingCollectionId]);

        await AssertPushed(sutProvider, userId);
        await sutProvider.GetDependency<IPushNotificationService>().Received(1)
            .PushAsync(Arg.Any<PushNotification<UserPushNotification>>());
    }

    [Theory, BitAutoData]
    public async Task NotifyCollectionMembersAsync_IgnoresAnOrganizationUserOfAnotherOrganization(
        SutProvider<RuleMemberSyncNotifier> sutProvider, Guid collectionId, Guid userId)
    {
        var member = Member(userId, organizationId: Guid.NewGuid());
        SetupCollection(sutProvider, collectionId, users: [member]);
        SetupOrganizationUsers(sutProvider, member);

        await sutProvider.Sut.NotifyCollectionMembersAsync(_organizationId, [collectionId]);

        await sutProvider.GetDependency<IPushNotificationService>().DidNotReceiveWithAnyArgs()
            .PushAsync(Arg.Any<PushNotification<UserPushNotification>>());
    }

    [Theory, BitAutoData]
    public async Task NotifyCollectionMembersAsync_NoCollections_DoesNothing(
        SutProvider<RuleMemberSyncNotifier> sutProvider)
    {
        await sutProvider.Sut.NotifyCollectionMembersAsync(_organizationId, []);

        await sutProvider.GetDependency<ICollectionRepository>().DidNotReceiveWithAnyArgs()
            .GetByIdWithAccessAsync(default);
        await sutProvider.GetDependency<IPushNotificationService>().DidNotReceiveWithAnyArgs()
            .PushAsync(Arg.Any<PushNotification<UserPushNotification>>());
    }

    [Theory, BitAutoData]
    public async Task NotifyCollectionMembersAsync_NoMembers_DoesNotLookUpUsersOrPush(
        SutProvider<RuleMemberSyncNotifier> sutProvider, Guid collectionId)
    {
        SetupCollection(sutProvider, collectionId);

        await sutProvider.Sut.NotifyCollectionMembersAsync(_organizationId, [collectionId]);

        await sutProvider.GetDependency<IOrganizationUserRepository>().DidNotReceiveWithAnyArgs()
            .GetManyAsync(default!);
        await sutProvider.GetDependency<IPushNotificationService>().DidNotReceiveWithAnyArgs()
            .PushAsync(Arg.Any<PushNotification<UserPushNotification>>());
    }

    // One failed push must not keep the others from being told, and the committed rule change must not fail.
    [Theory, BitAutoData]
    public async Task NotifyCollectionMembersAsync_AFailedPushDoesNotStopTheOthersOrThrow(
        SutProvider<RuleMemberSyncNotifier> sutProvider, Guid collectionId, Guid failingUser, Guid otherUser)
    {
        var failing = Member(failingUser);
        var other = Member(otherUser);
        SetupCollection(sutProvider, collectionId, users: [failing, other]);
        SetupOrganizationUsers(sutProvider, failing, other);
        sutProvider.GetDependency<IPushNotificationService>()
            .PushAsync(Arg.Is<PushNotification<UserPushNotification>>(p => p.TargetId == failingUser))
            .ThrowsAsync(new InvalidOperationException("push down"));

        await sutProvider.Sut.NotifyCollectionMembersAsync(_organizationId, [collectionId]);

        await AssertPushed(sutProvider, otherUser);
    }

    [Theory, BitAutoData]
    public async Task NotifyCollectionMembersAsync_AFailedLookupDoesNotThrow(
        SutProvider<RuleMemberSyncNotifier> sutProvider, Guid collectionId)
    {
        sutProvider.GetDependency<ICollectionRepository>().GetByIdWithAccessAsync(collectionId)
            .ThrowsAsync(new InvalidOperationException("database down"));

        await sutProvider.Sut.NotifyCollectionMembersAsync(_organizationId, [collectionId]);

        await sutProvider.GetDependency<IPushNotificationService>().DidNotReceiveWithAnyArgs()
            .PushAsync(Arg.Any<PushNotification<UserPushNotification>>());
    }

    private static OrganizationUser Member(
        Guid? userId, OrganizationUserStatusType status = OrganizationUserStatusType.Confirmed,
        Guid? organizationId = null)
        => new()
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            OrganizationId = organizationId ?? _organizationId,
            Status = status,
        };

    private static void SetupCollection(SutProvider<RuleMemberSyncNotifier> sutProvider, Guid collectionId,
        OrganizationUser[]? users = null, Guid[]? groups = null, Guid? organizationId = null)
    {
        var collection = new Collection { Id = collectionId, OrganizationId = organizationId ?? _organizationId };
        var access = new CollectionAccessDetails
        {
            Users = (users ?? []).Select(u => new CollectionAccessSelection { Id = u.Id }).ToList(),
            Groups = (groups ?? []).Select(g => new CollectionAccessSelection { Id = g }).ToList(),
        };
        sutProvider.GetDependency<ICollectionRepository>().GetByIdWithAccessAsync(collectionId)
            .Returns(Tuple.Create<Collection?, CollectionAccessDetails>(collection, access));
    }

    private static void SetupOrganizationUsers(SutProvider<RuleMemberSyncNotifier> sutProvider,
        params OrganizationUser[] organizationUsers)
        => sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetManyAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(call =>
            {
                var requested = call.Arg<IEnumerable<Guid>>().ToHashSet();
                return organizationUsers.Where(ou => requested.Contains(ou.Id)).ToList();
            });

    private static async Task AssertPushed(SutProvider<RuleMemberSyncNotifier> sutProvider, Guid userId)
        => await sutProvider.GetDependency<IPushNotificationService>().Received(1)
            .PushAsync(Arg.Is<PushNotification<UserPushNotification>>(p =>
                p.Type == PushType.SyncVault && p.Target == NotificationTarget.User && p.TargetId == userId
                && p.Payload.UserId == userId && !p.ExcludeCurrentContext));
}
