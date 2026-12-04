using Bit.Core.Exceptions;
using Bit.Pam.Enums;
using Bit.Pam.Models;
using Bit.Pam.Repositories;
using Bit.Services.Pam.OrganizationFeatures.Commands;
using Bit.Services.Pam.Services;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;

namespace Bit.Services.Pam.Test.Commands;

[SutProviderCustomize]
public class DeleteAccessRuleCommandTests
{
    [Theory, BitAutoData]
    public async Task DeleteAsync_HappyPath_HardDeletes(
        AccessRuleDetails existing, SutProvider<DeleteAccessRuleCommand> sutProvider)
    {
        sutProvider.GetDependency<IAccessRuleRepository>()
            .GetDetailsByIdAsync(existing.Id)
            .Returns(existing);

        await sutProvider.Sut.DeleteAsync(existing.OrganizationId, existing.Id, Guid.NewGuid());

        await sutProvider.GetDependency<IAccessRuleRepository>().Received(1)
            .DeleteAsync(existing);
    }

    [Theory, BitAutoData]
    public async Task DeleteAsync_MissingExisting_ThrowsNotFound(
        SutProvider<DeleteAccessRuleCommand> sutProvider)
    {
        sutProvider.GetDependency<IAccessRuleRepository>()
            .GetDetailsByIdAsync(Arg.Any<Guid>())
            .Returns((AccessRuleDetails?)null);

        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.DeleteAsync(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()));
        await sutProvider.GetDependency<IAccessRuleRepository>()
            .DidNotReceiveWithAnyArgs().DeleteAsync(default!);
    }

    [Theory, BitAutoData]
    public async Task DeleteAsync_WrongOrg_ThrowsNotFound(
        AccessRuleDetails existing, SutProvider<DeleteAccessRuleCommand> sutProvider)
    {
        sutProvider.GetDependency<IAccessRuleRepository>()
            .GetDetailsByIdAsync(existing.Id)
            .Returns(existing);

        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.DeleteAsync(Guid.NewGuid(), existing.Id, Guid.NewGuid()));
        await sutProvider.GetDependency<IAccessRuleRepository>()
            .DidNotReceiveWithAnyArgs().DeleteAsync(default!);
        await sutProvider.GetDependency<IAccessAuditEventEmitter>()
            .DidNotReceiveWithAnyArgs().EmitAsync(default!);
    }

    // The rule name is captured before the delete.
    [Theory, BitAutoData]
    public async Task DeleteAsync_EmitsAttemptThenOutcome_CarryingTheNameAndActor(AccessRuleDetails existing, Guid actorId)
    {
        var sutProvider = SetupSutProvider();
        existing.Name = "Production database";
        sutProvider.GetDependency<IAccessRuleRepository>().GetDetailsByIdAsync(existing.Id).Returns(existing);

        await sutProvider.Sut.DeleteAsync(existing.OrganizationId, existing.Id, actorId);

        var emitter = sutProvider.GetDependency<IAccessAuditEventEmitter>();
        await emitter.Received(1).EmitAsync(Arg.Is<AccessAuditEventData>(e =>
            e.Kind == AccessAuditEventKind.RuleDeleted && e.Phase == AccessAuditEventPhase.Attempt
            && e.OrganizationId == existing.OrganizationId && e.ActorId == actorId
            && e.AccessRuleId == existing.Id && e.RuleName == "Production database"
            && e.OccurredDate == _now));
        await emitter.Received(1).EmitAsync(Arg.Is<AccessAuditEventData>(e =>
            e.Kind == AccessAuditEventKind.RuleDeleted && e.Phase == AccessAuditEventPhase.Outcome
            && e.RuleName == "Production database"));
    }

    // Deleting an enabled rule un-gates its collections, but no push reaches the members' clients on its own.
    [Theory, BitAutoData]
    public async Task DeleteAsync_EnabledRule_NotifiesTheMembersOfItsCollections(
        AccessRuleDetails existing, List<Guid> collectionIds, Guid actorId)
    {
        var sutProvider = SetupSutProvider();
        existing.Enabled = true;
        existing.CollectionIds = collectionIds;
        sutProvider.GetDependency<IAccessRuleRepository>().GetDetailsByIdAsync(existing.Id).Returns(existing);

        await sutProvider.Sut.DeleteAsync(existing.OrganizationId, existing.Id, actorId);

        await sutProvider.GetDependency<IRuleMemberSyncNotifier>().Received(1).NotifyCollectionMembersAsync(
            existing.OrganizationId,
            Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.OrderBy(i => i).SequenceEqual(collectionIds.OrderBy(i => i))));
    }

    // The members resync from the committed state, so the push must follow the delete.
    [Theory, BitAutoData]
    public async Task DeleteAsync_EnabledRule_NotifiesOnlyAfterTheDelete(
        AccessRuleDetails existing, List<Guid> collectionIds)
    {
        var sutProvider = SetupSutProvider();
        existing.Enabled = true;
        existing.CollectionIds = collectionIds;
        sutProvider.GetDependency<IAccessRuleRepository>().GetDetailsByIdAsync(existing.Id).Returns(existing);

        await sutProvider.Sut.DeleteAsync(existing.OrganizationId, existing.Id, Guid.NewGuid());

        Received.InOrder(() =>
        {
            sutProvider.GetDependency<IAccessRuleRepository>().DeleteAsync(existing);
            sutProvider.GetDependency<IRuleMemberSyncNotifier>().NotifyCollectionMembersAsync(
                existing.OrganizationId, Arg.Any<IReadOnlyCollection<Guid>>());
        });
    }

    // A disabled rule gated nothing, so deleting it changes nothing for the members.
    [Theory, BitAutoData]
    public async Task DeleteAsync_DisabledRule_DoesNotNotify(AccessRuleDetails existing, List<Guid> collectionIds)
    {
        var sutProvider = SetupSutProvider();
        existing.Enabled = false;
        existing.CollectionIds = collectionIds;
        sutProvider.GetDependency<IAccessRuleRepository>().GetDetailsByIdAsync(existing.Id).Returns(existing);

        await sutProvider.Sut.DeleteAsync(existing.OrganizationId, existing.Id, Guid.NewGuid());

        await sutProvider.GetDependency<IRuleMemberSyncNotifier>().DidNotReceiveWithAnyArgs()
            .NotifyCollectionMembersAsync(default, default!);
    }

    [Theory, BitAutoData]
    public async Task DeleteAsync_MissingOrForeignRule_DoesNotNotify(
        AccessRuleDetails existing, SutProvider<DeleteAccessRuleCommand> sutProvider)
    {
        existing.Enabled = true;
        sutProvider.GetDependency<IAccessRuleRepository>().GetDetailsByIdAsync(existing.Id).Returns(existing);

        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.DeleteAsync(Guid.NewGuid(), existing.Id, Guid.NewGuid()));

        await sutProvider.GetDependency<IRuleMemberSyncNotifier>().DidNotReceiveWithAnyArgs()
            .NotifyCollectionMembersAsync(default, default!);
    }

    private static readonly DateTime _now = new(2026, 5, 21, 12, 0, 0, DateTimeKind.Utc);

    private static SutProvider<DeleteAccessRuleCommand> SetupSutProvider()
    {
        var sutProvider = new SutProvider<DeleteAccessRuleCommand>()
            .WithFakeTimeProvider()
            .Create();
        sutProvider.GetDependency<FakeTimeProvider>().SetUtcNow(_now);
        return sutProvider;
    }
}
