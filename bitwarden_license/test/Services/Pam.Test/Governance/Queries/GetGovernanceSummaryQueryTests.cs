using Bit.Core;
using Bit.Core.Exceptions;
using Bit.Pam.Entities;
using Bit.Pam.Enums;
using Bit.Pam.Models;
using Bit.Pam.Repositories;
using Bit.Services.Pam.Governance.Models;
using Bit.Services.Pam.Governance.Queries;
using Bit.Services.Pam.Governance.Services;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Bitwarden.Server.Sdk.Features;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;
using static Bit.Services.Pam.Test.Governance.GovernanceTestData;

namespace Bit.Services.Pam.Test.Governance.Queries;

[SutProviderCustomize]
public class GetGovernanceSummaryQueryTests
{
    private static SutProvider<GetGovernanceSummaryQuery> Setup(
        Guid organizationId,
        GovernanceInventory? inventory = null,
        AccessLease[]? leases = null,
        AccessRequestDetails[]? pending = null,
        PamRotationConfigDetails[]? configs = null,
        bool rotationEntitled = true,
        bool auditAvailable = true,
        GovernanceSensitiveItems? sensitive = null,
        GovernanceRuleChanges? ruleChanges = null)
    {
        var sutProvider = new SutProvider<GetGovernanceSummaryQuery>().WithFakeTimeProvider().Create();
        sutProvider.GetDependency<FakeTimeProvider>().SetUtcNow(Now);

        inventory ??= Inventory([], [], new());
        sutProvider.GetDependency<IGovernanceInventoryLoader>().LoadAsync(organizationId).Returns(inventory);
        sutProvider.GetDependency<IAccessLeaseRepository>()
            .GetManyActiveByCollectionIdsAsync(Arg.Any<IEnumerable<Guid>>(), Now).Returns(leases ?? []);
        sutProvider.GetDependency<IAccessRequestRepository>()
            .GetManyInboxPendingByCollectionIdsAsync(Arg.Any<IEnumerable<Guid>>(), Now).Returns(pending ?? []);
        sutProvider.GetDependency<IPamRotationConfigRepository>()
            .GetManyDetailsByOrganizationIdAsync(organizationId).Returns(configs ?? []);
        sutProvider.GetDependency<IFeatureService>().IsEnabled(FeatureFlagKeys.PamAccessConnector).Returns(rotationEntitled);
        sutProvider.GetDependency<IGovernanceAuditReader>().IsAvailable.Returns(auditAvailable);
        sutProvider.GetDependency<IGovernanceSensitivityReader>()
            .ReadAsync(organizationId, Arg.Any<DateTime>(), Arg.Any<DateTime>(), Arg.Any<IEnumerable<PamRotationConfigDetails>>())
            .Returns(sensitive ?? new GovernanceSensitiveItems(new HashSet<Guid>(), true));
        sutProvider.GetDependency<IGovernanceRuleChangeReader>()
            .ReadAsync(organizationId, Arg.Any<DateTime>(), Arg.Any<DateTime>())
            .Returns(ruleChanges ?? new GovernanceRuleChanges([], false));
        return sutProvider;
    }

    private static AccessLease Lease(TimeSpan remaining) => new() { NotAfter = Now + remaining, NotBefore = Now.AddHours(-1) };

    private static AccessRequestDetails Pending(TimeSpan age, Guid? extensionOf = null) =>
        new() { CreationDate = Now - age, ExtensionOfLeaseId = extensionOf };

    [Theory, BitAutoData]
    public async Task GetAsync_ComposesCoverageGapsAndSensitivityFromTheInventory(Guid organizationId)
    {
        var inventory = Inventory(
            [Rule(10, true, 1), Rule(11, false, 3)],
            [1, 2, 3],
            new() { [100] = [1, 2], [101] = [2], [102] = [1] });
        var sutProvider = Setup(organizationId, inventory,
            sensitive: new GovernanceSensitiveItems(new HashSet<Guid> { Id(101) }, CredentialAccessIncluded: false));

        var summary = await sutProvider.Sut.GetAsync(organizationId, null, null);

        Assert.Equal(3, summary.Coverage.CollectionsTotal);
        Assert.Equal(1, summary.Coverage.CollectionsGoverned);
        Assert.Equal(1, summary.Coverage.CollectionsCoveredOnlyByDisabledRule);
        Assert.Equal(3, summary.Coverage.ItemsTotal);
        Assert.Equal(2, summary.Coverage.ItemsGoverned);
        Assert.Equal(1, summary.Coverage.ItemsSensitiveAndUngoverned);
        Assert.Equal(1, summary.GatingGapCount);
        Assert.False(summary.CredentialAccessIncluded);
        Assert.Equal(Now, summary.GeneratedDate);
        Assert.Equal(Now.AddDays(-30), summary.WindowStart);
        Assert.Equal(Now, summary.WindowEnd);
    }

    [Theory, BitAutoData]
    public async Task GetAsync_ReadsRequestsAndLeasesThroughEveryOrganizationCollection(Guid organizationId)
    {
        var inventory = Inventory([], [1], new(), otherCollections: [9]);
        var sutProvider = Setup(organizationId, inventory);

        await sutProvider.Sut.GetAsync(organizationId, null, null);

        await sutProvider.GetDependency<IAccessLeaseRepository>().Received(1).GetManyActiveByCollectionIdsAsync(
            Arg.Is<IEnumerable<Guid>>(ids => ids.OrderBy(i => i).SequenceEqual(new[] { Id(1), Id(9) })), Now);
        await sutProvider.GetDependency<IAccessRequestRepository>().Received(1).GetManyInboxPendingByCollectionIdsAsync(
            Arg.Is<IEnumerable<Guid>>(ids => ids.Count() == 2), Now);
    }

    [Theory, BitAutoData]
    public async Task GetAsync_Leases_CountEndingSoonAtTheFiveMinuteThreshold(Guid organizationId)
    {
        var sutProvider = Setup(organizationId, leases:
        [
            Lease(TimeSpan.FromMinutes(5)),      // exactly the threshold is ending soon
            Lease(TimeSpan.FromMinutes(5.01)),
            Lease(TimeSpan.FromSeconds(30)),
            Lease(TimeSpan.FromHours(3)),
        ]);

        var summary = await sutProvider.Sut.GetAsync(organizationId, null, null);

        Assert.Equal(4, summary.Leases.Active);
        Assert.Equal(2, summary.Leases.EndingSoon);
    }

    [Theory, BitAutoData]
    public async Task GetAsync_Approvals_CountPendingOverdueAndTheOldest(Guid organizationId)
    {
        var sutProvider = Setup(organizationId, pending:
        [
            Pending(TimeSpan.FromHours(2)),
            Pending(TimeSpan.FromHours(24)),   // exactly the threshold is overdue
            Pending(TimeSpan.FromDays(3)),
            Pending(TimeSpan.FromDays(9), extensionOf: Guid.NewGuid()), // an extension is never awaiting an answer
        ]);

        var summary = await sutProvider.Sut.GetAsync(organizationId, null, null);

        Assert.Equal(3, summary.Approvals.Pending);
        Assert.Equal(2, summary.Approvals.Overdue);
        Assert.Equal(Now.AddDays(-3), summary.Approvals.OldestPendingDate);
    }

    [Theory, BitAutoData]
    public async Task GetAsync_NothingPending_HasNoOldestTimestamp(Guid organizationId)
    {
        var summary = await Setup(organizationId).Sut.GetAsync(organizationId, null, null);

        Assert.Equal(0, summary.Approvals.Pending);
        Assert.Null(summary.Approvals.OldestPendingDate);
    }

    [Theory, BitAutoData]
    public async Task GetAsync_RotationEntitled_ReportsHealth(Guid organizationId)
    {
        var sutProvider = Setup(organizationId, configs:
            [new PamRotationConfigDetails { Enabled = false }, new PamRotationConfigDetails { Enabled = true }]);

        var summary = await sutProvider.Sut.GetAsync(organizationId, null, null);

        Assert.NotNull(summary.Rotation);
        Assert.Equal(2, summary.Rotation.Configs);
        Assert.Equal(1, summary.Rotation.Paused);
    }

    [Theory, BitAutoData]
    public async Task GetAsync_RotationNotEntitled_IsNull(Guid organizationId)
    {
        var sutProvider = Setup(organizationId, configs: [new PamRotationConfigDetails()], rotationEntitled: false);

        var summary = await sutProvider.Sut.GetAsync(organizationId, null, null);

        Assert.Null(summary.Rotation);
    }

    [Theory, BitAutoData]
    public async Task GetAsync_RuleChanges_AreCountedByKindInTheWindow(Guid organizationId)
    {
        var sutProvider = Setup(organizationId, ruleChanges: new GovernanceRuleChanges(
        [
            new(Id(1), AccessAuditEventKind.RuleCreated, Now.AddDays(-1)),
            new(Id(1), AccessAuditEventKind.RuleUpdated, Now.AddDays(-2)),
            new(Id(1), AccessAuditEventKind.RuleUpdated, Now.AddDays(-3)),
            new(Id(2), AccessAuditEventKind.RuleDeleted, Now.AddDays(-4)),
            new(Id(3), AccessAuditEventKind.RuleDeleted, Now.AddDays(-45)),
        ], Truncated: true));

        var summary = await sutProvider.Sut.GetAsync(organizationId, null, null);

        Assert.NotNull(summary.RuleChanges);
        Assert.Equal(1, summary.RuleChanges.Created);
        Assert.Equal(2, summary.RuleChanges.Updated);
        Assert.Equal(1, summary.RuleChanges.Deleted);
        Assert.True(summary.RuleChanges.Truncated);
    }

    [Theory, BitAutoData]
    public async Task GetAsync_AuditKillSwitchOn_WithdrawsRuleChangesWithoutReadingTheTrail(Guid organizationId)
    {
        var sutProvider = Setup(organizationId, auditAvailable: false);

        var summary = await sutProvider.Sut.GetAsync(organizationId, null, null);

        Assert.Null(summary.RuleChanges);
        await sutProvider.GetDependency<IGovernanceRuleChangeReader>().DidNotReceiveWithAnyArgs()
            .ReadAsync(default, default, default);
    }

    [Theory, BitAutoData]
    public async Task GetAsync_PassesTheResolvedWindowToTheSensitivityRead(Guid organizationId)
    {
        var sutProvider = Setup(organizationId);

        var summary = await sutProvider.Sut.GetAsync(organizationId, Now.AddDays(-7), Now.AddDays(-1));

        Assert.Equal(Now.AddDays(-7), summary.WindowStart);
        Assert.Equal(Now.AddDays(-1), summary.WindowEnd);
        await sutProvider.GetDependency<IGovernanceSensitivityReader>().Received(1)
            .ReadAsync(organizationId, Now.AddDays(-7), Now.AddDays(-1), Arg.Any<IEnumerable<PamRotationConfigDetails>>());
    }

    [Theory, BitAutoData]
    public async Task GetAsync_ARangeBeyondRetention_IsRejectedBeforeAnyRead(Guid organizationId)
    {
        var sutProvider = Setup(organizationId);

        await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.GetAsync(organizationId, Now.AddDays(-200), Now));

        await sutProvider.GetDependency<IGovernanceInventoryLoader>().DidNotReceiveWithAnyArgs().LoadAsync(default);
    }
}
