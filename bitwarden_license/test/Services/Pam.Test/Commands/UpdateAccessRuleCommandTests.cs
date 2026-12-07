using Bit.Core.Exceptions;
using Bit.Core.Repositories;
using Bit.Pam.Entities;
using Bit.Pam.Enums;
using Bit.Pam.Models;
using Bit.Pam.Repositories;
using Bit.Services.Pam.OrganizationFeatures.Commands;
using Bit.Services.Pam.Services;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Bit.Services.Pam.Test.Commands;

/// <summary>
/// Validation lives in <see cref="AccessRuleWriteValidator"/> and its tests; these cover persistence, timestamps and
/// collection links.
/// </summary>
[SutProviderCustomize]
public class UpdateAccessRuleCommandTests
{
    private static readonly DateTime _now = new(2026, 5, 21, 12, 0, 0, DateTimeKind.Utc);

    [Theory, BitAutoData]
    public async Task UpdateAsync_HappyPath_UpdatesFieldsAndBumpsRevision(AccessRuleDetails existing, AccessRule update)
    {
        var sutProvider = SetupSutProvider();
        var orgId = existing.OrganizationId;
        existing.CollectionIds = [];
        update.Name = "renamed";
        update.Description = "new description";
        update.Conditions = """[{"kind":"human_approval"}]""";
        update.SingleActiveLease = true;
        update.DefaultLeaseDurationSeconds = 3600;
        update.MaxLeaseDurationSeconds = 28800;
        update.AllowsExtensions = true;
        update.MaxExtensionDurationSeconds = 7200;
        sutProvider.GetDependency<IAccessRuleRepository>()
            .GetDetailsByIdAsync(existing.Id)
            .Returns(existing);
        SetupValidator(sutProvider, orgId, existing.Id, []);

        var result = await sutProvider.Sut.UpdateAsync(orgId, existing.Id, update, []);

        Assert.Equal("renamed", result.Name);
        Assert.Equal("new description", result.Description);
        Assert.Equal(update.Conditions, result.Conditions);
        Assert.True(result.SingleActiveLease);
        Assert.Equal(3600, result.DefaultLeaseDurationSeconds);
        Assert.Equal(28800, result.MaxLeaseDurationSeconds);
        Assert.True(result.AllowsExtensions);
        Assert.Equal(7200, result.MaxExtensionDurationSeconds);
        Assert.Equal(_now, result.RevisionDate);
        await sutProvider.GetDependency<IAccessRuleRepository>().Received(1)
            .ReplaceAsync(Arg.Is<AccessRule>(r =>
                r.Id == existing.Id && r.Name == "renamed" && r.Description == "new description"
                && r.SingleActiveLease
                && r.DefaultLeaseDurationSeconds == 3600 && r.MaxLeaseDurationSeconds == 28800
                && r.AllowsExtensions && r.MaxExtensionDurationSeconds == 7200));
        // The rule under update is excluded from the validator's uniqueness and conflict checks by its own id.
        await sutProvider.GetDependency<IAccessRuleWriteValidator>().Received(1)
            .ValidateAsync(orgId, update, Arg.Any<IEnumerable<Guid>>(), existing.Id);
    }

    [Theory, BitAutoData]
    public async Task UpdateAsync_ReplacesCollections_AssignsNewAndClearsRemoved(AccessRuleDetails existing,
        AccessRule update, Guid keptId, Guid addedId)
    {
        var sutProvider = SetupSutProvider();
        var orgId = existing.OrganizationId;
        update.Name = "renamed";
        var desired = new[] { keptId, addedId };
        var removedId = Guid.NewGuid();
        existing.CollectionIds = [keptId, removedId];
        sutProvider.GetDependency<IAccessRuleRepository>()
            .GetDetailsByIdAsync(existing.Id)
            .Returns(existing);
        SetupValidator(sutProvider, orgId, existing.Id, [.. desired]);

        var result = await sutProvider.Sut.UpdateAsync(orgId, existing.Id, update, desired);

        Assert.Equal(desired, result.CollectionIds);
        await sutProvider.GetDependency<ICollectionRepository>().Received(1)
            .SetAccessRuleAssociationsAsync(orgId, existing.Id,
                Arg.Is<IEnumerable<Guid>>(ids => ids.OrderBy(x => x).SequenceEqual(desired.OrderBy(x => x))),
                Arg.Is<IEnumerable<Guid>>(ids => ids.SequenceEqual(new[] { removedId })));
    }

    [Theory, BitAutoData]
    public async Task UpdateAsync_EmptyCollections_ClearsAll(AccessRuleDetails existing, AccessRule update)
    {
        var sutProvider = SetupSutProvider();
        var orgId = existing.OrganizationId;
        update.Name = "renamed";
        var currentId = Guid.NewGuid();
        existing.CollectionIds = [currentId];
        sutProvider.GetDependency<IAccessRuleRepository>()
            .GetDetailsByIdAsync(existing.Id)
            .Returns(existing);
        SetupValidator(sutProvider, orgId, existing.Id, []);

        var result = await sutProvider.Sut.UpdateAsync(orgId, existing.Id, update, []);

        Assert.Empty(result.CollectionIds);
        await sutProvider.GetDependency<ICollectionRepository>().Received(1)
            .SetAccessRuleAssociationsAsync(orgId, existing.Id,
                Arg.Is<IEnumerable<Guid>>(ids => !ids.Any()),
                Arg.Is<IEnumerable<Guid>>(ids => ids.SequenceEqual(new[] { currentId })));
    }

    [Theory, BitAutoData]
    public async Task UpdateAsync_MissingExisting_ThrowsNotFoundWithoutValidating(AccessRule update)
    {
        var sutProvider = SetupSutProvider();
        sutProvider.GetDependency<IAccessRuleRepository>()
            .GetDetailsByIdAsync(Arg.Any<Guid>())
            .Returns((AccessRuleDetails?)null);

        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.UpdateAsync(Guid.NewGuid(), Guid.NewGuid(), update, []));
        await sutProvider.GetDependency<IAccessRuleWriteValidator>().DidNotReceiveWithAnyArgs()
            .ValidateAsync(default, default!, default!, default);
    }

    [Theory, BitAutoData]
    public async Task UpdateAsync_WrongOrg_ThrowsNotFound(AccessRuleDetails existing, AccessRule update)
    {
        var sutProvider = SetupSutProvider();
        var differentOrg = Guid.NewGuid();
        sutProvider.GetDependency<IAccessRuleRepository>()
            .GetDetailsByIdAsync(existing.Id)
            .Returns(existing);

        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.UpdateAsync(differentOrg, existing.Id, update, []));
        await sutProvider.GetDependency<IAccessRuleWriteValidator>().DidNotReceiveWithAnyArgs()
            .ValidateAsync(default, default!, default!, default);
    }

    [Theory, BitAutoData]
    public async Task UpdateAsync_ValidationFails_DoesNotPersist(AccessRuleDetails existing, AccessRule update)
    {
        var sutProvider = SetupSutProvider();
        sutProvider.GetDependency<IAccessRuleRepository>()
            .GetDetailsByIdAsync(existing.Id)
            .Returns(existing);
        sutProvider.GetDependency<IAccessRuleWriteValidator>()
            .ValidateAsync(Arg.Any<Guid>(), Arg.Any<AccessRule>(), Arg.Any<IEnumerable<Guid>>(), Arg.Any<Guid?>())
            .ThrowsAsync(new BadRequestException("A rule with that name already exists."));

        var ex = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.UpdateAsync(existing.OrganizationId, existing.Id, update, []));
        Assert.Equal("A rule with that name already exists.", ex.Message);
        await sutProvider.GetDependency<IAccessRuleRepository>().DidNotReceiveWithAnyArgs().ReplaceAsync(default!);
        await sutProvider.GetDependency<ICollectionRepository>().DidNotReceiveWithAnyArgs()
            .SetAccessRuleAssociationsAsync(default, default, default!, default!);
    }

    [Theory, BitAutoData]
    public async Task UpdateAsync_EmitsAttemptThenOutcome_WithTheNewNameAndEditorAsActor(
        AccessRuleDetails existing, AccessRule update, Guid editorId)
    {
        var sutProvider = SetupSutProvider();
        var orgId = existing.OrganizationId;
        existing.CollectionIds = [];
        existing.Name = "before";
        update.Name = "after";
        update.LastEditedBy = editorId;
        sutProvider.GetDependency<IAccessRuleRepository>().GetDetailsByIdAsync(existing.Id).Returns(existing);
        SetupValidator(sutProvider, orgId, existing.Id, []);

        await sutProvider.Sut.UpdateAsync(orgId, existing.Id, update, []);

        var emitter = sutProvider.GetDependency<IAccessAuditEventEmitter>();
        await emitter.Received(1).EmitAsync(Arg.Is<AccessAuditEventData>(e =>
            e.Kind == AccessAuditEventKind.RuleUpdated && e.Phase == AccessAuditEventPhase.Attempt
            && e.OrganizationId == orgId && e.ActorId == editorId && e.AccessRuleId == existing.Id
            && e.RuleName == "after" && e.OccurredDate == _now));
        await emitter.Received(1).EmitAsync(Arg.Is<AccessAuditEventData>(e =>
            e.Kind == AccessAuditEventKind.RuleUpdated && e.Phase == AccessAuditEventPhase.Outcome
            && e.AccessRuleId == existing.Id && e.RuleName == "after"));
    }

    [Theory, BitAutoData]
    public async Task UpdateAsync_WrongOrg_EmitsNothing(AccessRuleDetails existing, AccessRule update)
    {
        var sutProvider = SetupSutProvider();
        sutProvider.GetDependency<IAccessRuleRepository>().GetDetailsByIdAsync(existing.Id).Returns(existing);

        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.UpdateAsync(Guid.NewGuid(), existing.Id, update, []));

        await sutProvider.GetDependency<IAccessAuditEventEmitter>()
            .DidNotReceiveWithAnyArgs().EmitAsync(default!);
    }

    // Deactivating or reactivating a rule flips the gating of every collection it keeps, but no push reaches the
    // members' clients on its own, so a browser extension keeps showing the old copies of the items.
    [Theory, BitAutoData]
    public async Task UpdateAsync_RuleDeactivated_NotifiesTheMembersOfTheCollectionsItKeeps(
        AccessRuleDetails existing, AccessRule update, Guid keptA, Guid keptB)
    {
        var notified = await UpdateAndGetNotified(existing, update, enabledBefore: true, enabledNow: false,
            before: [keptA, keptB], after: [keptA, keptB]);

        Assert.Equal(Sorted(keptA, keptB), Sorted(notified!));
    }

    [Theory, BitAutoData]
    public async Task UpdateAsync_RuleReactivated_NotifiesTheMembersOfTheCollectionsItKeeps(
        AccessRuleDetails existing, AccessRule update, Guid keptA, Guid keptB)
    {
        var notified = await UpdateAndGetNotified(existing, update, enabledBefore: false, enabledNow: true,
            before: [keptA, keptB], after: [keptA, keptB]);

        Assert.Equal(Sorted(keptA, keptB), Sorted(notified!));
    }

    [Theory, BitAutoData]
    public async Task UpdateAsync_EnabledRuleGainsACollection_NotifiesOnlyThatCollection(
        AccessRuleDetails existing, AccessRule update, Guid kept, Guid added)
    {
        var notified = await UpdateAndGetNotified(existing, update, enabledBefore: true, enabledNow: true,
            before: [kept], after: [kept, added]);

        Assert.Equal(Sorted(added), Sorted(notified!));
    }

    [Theory, BitAutoData]
    public async Task UpdateAsync_EnabledRuleLosesACollection_NotifiesOnlyThatCollection(
        AccessRuleDetails existing, AccessRule update, Guid kept, Guid removed)
    {
        var notified = await UpdateAndGetNotified(existing, update, enabledBefore: true, enabledNow: true,
            before: [kept, removed], after: [kept]);

        Assert.Equal(Sorted(removed), Sorted(notified!));
    }

    [Theory, BitAutoData]
    public async Task UpdateAsync_EnabledRuleSwapsCollections_NotifiesTheAddedAndTheRemoved(
        AccessRuleDetails existing, AccessRule update, Guid kept, Guid added, Guid removed)
    {
        var notified = await UpdateAndGetNotified(existing, update, enabledBefore: true, enabledNow: true,
            before: [kept, removed], after: [kept, added]);

        Assert.Equal(Sorted(added, removed), Sorted(notified!));
    }

    // Only the rule's gating matters to the members, not its name or duration.
    [Theory, BitAutoData]
    public async Task UpdateAsync_OnlyOtherFieldsChange_DoesNotNotify(
        AccessRuleDetails existing, AccessRule update, Guid keptA, Guid keptB)
    {
        update.Name = "renamed";

        var notified = await UpdateAndGetNotified(existing, update, enabledBefore: true, enabledNow: true,
            before: [keptA, keptB], after: [keptA, keptB]);

        Assert.Null(notified);
    }

    [Theory, BitAutoData]
    public async Task UpdateAsync_DisabledRuleStaysDisabled_DoesNotNotifyWhateverTheCollections(
        AccessRuleDetails existing, AccessRule update, Guid kept, Guid added, Guid removed)
    {
        var notified = await UpdateAndGetNotified(existing, update, enabledBefore: false, enabledNow: false,
            before: [kept, removed], after: [kept, added]);

        Assert.Null(notified);
    }

    // The rule was off, so the collection it loses was not gated; the one it gains is gated now.
    [Theory, BitAutoData]
    public async Task UpdateAsync_ReactivatedWhileMovingCollections_SkipsTheOneItNoLongerGoverned(
        AccessRuleDetails existing, AccessRule update, Guid kept, Guid added, Guid removed)
    {
        var notified = await UpdateAndGetNotified(existing, update, enabledBefore: false, enabledNow: true,
            before: [kept, removed], after: [kept, added]);

        Assert.Equal(Sorted(kept, added), Sorted(notified!));
    }

    // The rule was on, so the collection it loses was gated; the one it gains is not governed by it any more.
    [Theory, BitAutoData]
    public async Task UpdateAsync_DeactivatedWhileMovingCollections_SkipsTheOneItNowGovernsWhileOff(
        AccessRuleDetails existing, AccessRule update, Guid kept, Guid added, Guid removed)
    {
        var notified = await UpdateAndGetNotified(existing, update, enabledBefore: true, enabledNow: false,
            before: [kept, removed], after: [kept, added]);

        Assert.Equal(Sorted(kept, removed), Sorted(notified!));
    }

    // The members resync from the committed state, so the push must follow the collection links.
    [Theory, BitAutoData]
    public async Task UpdateAsync_RuleDeactivated_NotifiesOnlyAfterTheLinksAreWritten(
        AccessRuleDetails existing, AccessRule update, Guid kept)
    {
        var sutProvider = SetupSutProvider();
        Arrange(sutProvider, existing, update, enabledBefore: true, enabledNow: false, before: [kept], after: [kept]);

        await sutProvider.Sut.UpdateAsync(existing.OrganizationId, existing.Id, update, [kept]);

        Received.InOrder(() =>
        {
            sutProvider.GetDependency<IAccessRuleRepository>().ReplaceAsync(Arg.Any<AccessRule>());
            sutProvider.GetDependency<ICollectionRepository>().SetAccessRuleAssociationsAsync(
                existing.OrganizationId, existing.Id, Arg.Any<IEnumerable<Guid>>(), Arg.Any<IEnumerable<Guid>>());
            sutProvider.GetDependency<IRuleMemberSyncNotifier>().NotifyCollectionMembersAsync(
                existing.OrganizationId, Arg.Any<IReadOnlyCollection<Guid>>());
        });
    }

    [Theory, BitAutoData]
    public async Task UpdateAsync_WrongOrg_DoesNotNotify(AccessRuleDetails existing, AccessRule update)
    {
        var sutProvider = SetupSutProvider();
        existing.Enabled = true;
        sutProvider.GetDependency<IAccessRuleRepository>().GetDetailsByIdAsync(existing.Id).Returns(existing);

        await Assert.ThrowsAsync<NotFoundException>(
            () => sutProvider.Sut.UpdateAsync(Guid.NewGuid(), existing.Id, update, []));

        await sutProvider.GetDependency<IRuleMemberSyncNotifier>().DidNotReceiveWithAnyArgs()
            .NotifyCollectionMembersAsync(default, default!);
    }

    [Theory, BitAutoData]
    public async Task UpdateAsync_ValidationFails_DoesNotNotify(
        AccessRuleDetails existing, AccessRule update, Guid kept)
    {
        var sutProvider = SetupSutProvider();
        existing.Enabled = true;
        existing.CollectionIds = [kept];
        sutProvider.GetDependency<IAccessRuleRepository>().GetDetailsByIdAsync(existing.Id).Returns(existing);
        sutProvider.GetDependency<IAccessRuleWriteValidator>()
            .ValidateAsync(existing.OrganizationId, Arg.Any<AccessRule>(), Arg.Any<IEnumerable<Guid>>(), existing.Id)
            .ThrowsAsync(new BadRequestException("invalid"));

        await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.UpdateAsync(existing.OrganizationId, existing.Id, update, []));

        await sutProvider.GetDependency<IRuleMemberSyncNotifier>().DidNotReceiveWithAnyArgs()
            .NotifyCollectionMembersAsync(default, default!);
    }

    private static void Arrange(SutProvider<UpdateAccessRuleCommand> sutProvider, AccessRuleDetails existing,
        AccessRule update, bool enabledBefore, bool enabledNow, Guid[] before, Guid[] after)
    {
        existing.Enabled = enabledBefore;
        existing.CollectionIds = before;
        update.Enabled = enabledNow;
        sutProvider.GetDependency<IAccessRuleRepository>().GetDetailsByIdAsync(existing.Id).Returns(existing);
        SetupValidator(sutProvider, existing.OrganizationId, existing.Id, [.. after]);
    }

    /// <returns>The collections the members of which were notified, or null when no one was.</returns>
    private static async Task<IReadOnlyCollection<Guid>?> UpdateAndGetNotified(AccessRuleDetails existing,
        AccessRule update, bool enabledBefore, bool enabledNow, Guid[] before, Guid[] after)
    {
        var sutProvider = SetupSutProvider();
        Arrange(sutProvider, existing, update, enabledBefore, enabledNow, before, after);
        IReadOnlyCollection<Guid>? notified = null;
        sutProvider.GetDependency<IRuleMemberSyncNotifier>()
            .When(n => n.NotifyCollectionMembersAsync(existing.OrganizationId, Arg.Any<IReadOnlyCollection<Guid>>()))
            .Do(call => notified = call.ArgAt<IReadOnlyCollection<Guid>>(1));

        await sutProvider.Sut.UpdateAsync(existing.OrganizationId, existing.Id, update, after);

        return notified;
    }

    private static Guid[] Sorted(params Guid[] ids) => [.. ids.OrderBy(id => id)];

    private static Guid[] Sorted(IEnumerable<Guid> ids) => [.. ids.OrderBy(id => id)];

    private static void SetupValidator(SutProvider<UpdateAccessRuleCommand> sutProvider, Guid organizationId,
        Guid existingRuleId, List<Guid> validatedCollectionIds)
        => sutProvider.GetDependency<IAccessRuleWriteValidator>()
            .ValidateAsync(organizationId, Arg.Any<AccessRule>(), Arg.Any<IEnumerable<Guid>>(), existingRuleId)
            .Returns(validatedCollectionIds);

    private static SutProvider<UpdateAccessRuleCommand> SetupSutProvider()
    {
        var sutProvider = new SutProvider<UpdateAccessRuleCommand>()
            .WithFakeTimeProvider()
            .Create();
        sutProvider.GetDependency<FakeTimeProvider>().SetUtcNow(_now);
        return sutProvider;
    }
}
