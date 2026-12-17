using Bit.Pam.Enums;
using Bit.Services.Pam.Governance.Api.Endpoints.Handlers;
using Bit.Services.Pam.Governance.Api.Models.Request;
using Bit.Services.Pam.Governance.Models;
using Bit.Services.Pam.Governance.Queries.Interfaces;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using Xunit;
using static Bit.Services.Pam.Test.Governance.GovernanceTestData;

namespace Bit.Services.Pam.Test.Governance.Api;

[SutProviderCustomize]
public class GovernanceEndpointsHandlerTests
{
    private static GovernanceSummary Summary(
        GovernanceRotationSummary? rotation = null, GovernanceRuleChangeCounts? changes = null) => new(
        GeneratedDate: Now,
        WindowStart: Now.AddDays(-30),
        WindowEnd: Now,
        Coverage: new GovernanceCoverage(42, 30, 3, 900, 700, 40, 6, 5, 4, 1, []),
        CredentialAccessIncluded: true,
        GatingGapCount: 7,
        Leases: new GovernanceLeaseSummary(11, 2),
        Approvals: new GovernanceApprovalSummary(4, 1, new DateTime(2026, 11, 1, 8, 30, 0, DateTimeKind.Unspecified)),
        Rotation: rotation,
        RuleChanges: changes);

    [Theory, BitAutoData]
    public async Task GetSummary_MapsEveryFigure(Guid orgId, SutProvider<GovernanceEndpointsHandler> sutProvider)
    {
        sutProvider.GetDependency<IGetGovernanceSummaryQuery>().GetAsync(orgId, null, null).Returns(Summary(
            new GovernanceRotationSummary(10, 5, 1, 2, 1, 3, 4),
            new GovernanceRuleChangeCounts(2, 3, 1, false)));

        var model = await sutProvider.Sut.GetSummary(orgId, new GovernanceRangeRequestModel());

        Assert.Equal("governanceSummary", model.Object);
        Assert.Equal(42, model.Collections.Total);
        Assert.Equal(30, model.Collections.Governed);
        Assert.Equal(12, model.Collections.Ungoverned);
        Assert.Equal(3, model.Collections.CoveredOnlyByDisabledRule);
        Assert.Equal(900, model.Items.Total);
        Assert.Equal(200, model.Items.Ungoverned);
        Assert.Equal(6, model.Items.SensitiveAndUngoverned);
        Assert.True(model.Items.CredentialAccessIncluded);
        Assert.Equal(1, model.Rules.Disabled);
        Assert.Equal(7, model.GatingGaps.Count);
        Assert.Equal(300, model.Leases.EndingSoonThresholdSeconds);
        Assert.Equal(86400, model.Approvals.OverdueAfterSeconds);
        Assert.Equal(DateTimeKind.Utc, model.Approvals.OldestPendingAt!.Value.Kind);
        Assert.Equal(3, model.Rotation!.Overdue);
        Assert.Equal(3, model.RuleChanges!.Updated);
    }

    [Theory, BitAutoData]
    public async Task GetSummary_NotEntitledOrWithdrawnSections_AreNull(
        Guid orgId, SutProvider<GovernanceEndpointsHandler> sutProvider)
    {
        sutProvider.GetDependency<IGetGovernanceSummaryQuery>().GetAsync(orgId, null, null).Returns(Summary());

        var model = await sutProvider.Sut.GetSummary(orgId, new GovernanceRangeRequestModel());

        Assert.Null(model.Rotation);
        Assert.Null(model.RuleChanges);
    }

    [Theory, BitAutoData]
    public async Task GetSummary_PassesTheRequestedRangeAsUtc(Guid orgId, SutProvider<GovernanceEndpointsHandler> sutProvider)
    {
        sutProvider.GetDependency<IGetGovernanceSummaryQuery>()
            .GetAsync(orgId, Arg.Any<DateTime?>(), Arg.Any<DateTime?>()).Returns(Summary());

        await sutProvider.Sut.GetSummary(orgId, new GovernanceRangeRequestModel { Start = Now.AddDays(-3), End = Now });

        await sutProvider.GetDependency<IGetGovernanceSummaryQuery>().Received(1).GetAsync(orgId, Now.AddDays(-3), Now);
    }

    [Theory, BitAutoData]
    public async Task GetCollectionCoverage_MapsRowsTotalsAndNextToken(
        Guid orgId, SutProvider<GovernanceEndpointsHandler> sutProvider)
    {
        var collectionId = Guid.NewGuid();
        sutProvider.GetDependency<IListGovernanceCoverageQuery>()
            .ListAsync(orgId, null, null, true, 100, 50)
            .Returns(new GovernanceCoveragePage(
                new GovernancePage<CollectionCoverage>(
                    [new CollectionCoverage(collectionId, 12, false, true, 3)], 151, 150),
                CredentialAccessIncluded: false));

        var model = await sutProvider.Sut.GetCollectionCoverage(orgId, new GovernanceCoverageRequestModel
        {
            UngovernedOnly = true,
            PageSize = 50,
            ContinuationToken = GovernancePaging.Encode(100),
        });

        var row = Assert.Single(model.Data);
        Assert.Equal("governanceCollectionCoverage", row.Object);
        Assert.Equal(collectionId, row.CollectionId);
        Assert.Equal(12, row.ItemCount);
        Assert.False(row.Governed);
        Assert.True(row.CoveredOnlyByDisabledRule);
        Assert.Equal(3, row.SensitiveItemCount);
        Assert.Equal(151, model.TotalCount);
        Assert.Equal(GovernancePaging.Encode(150), model.ContinuationToken);
        Assert.False(model.CredentialAccessIncluded);
    }

    [Theory, BitAutoData]
    public async Task GetGatingGaps_MapsIdsOnly(Guid orgId, SutProvider<GovernanceEndpointsHandler> sutProvider)
    {
        var (cipher, gated, ungated, rule) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        sutProvider.GetDependency<IListGatingGapsQuery>().ListAsync(orgId, 0, 100)
            .Returns(new GovernancePage<GatingGap>([new GatingGap(cipher, [gated], [ungated], [rule])], 1, null));

        var model = await sutProvider.Sut.GetGatingGaps(orgId, new GovernancePageRequestModel());

        var row = Assert.Single(model.Data);
        Assert.Equal(cipher, row.CipherId);
        Assert.Equal([gated], row.GatedCollectionIds);
        Assert.Equal([ungated], row.UngatedCollectionIds);
        Assert.Equal([rule], row.GatingRuleIds);
        Assert.Null(model.ContinuationToken);
        Assert.Equal(1, model.TotalCount);
    }

    [Theory, BitAutoData]
    public async Task GetActivity_MapsTheSeries(Guid orgId, SutProvider<GovernanceEndpointsHandler> sutProvider)
    {
        sutProvider.GetDependency<IGetGovernanceActivityQuery>().GetAsync(orgId, null, null).Returns(
            new GovernanceActivity(Now.AddDays(-1), Now,
            [
                new GovernanceActivityPoint(new DateOnly(2026, 11, 2), 3, 2, 1, 0, 1),
                new GovernanceActivityPoint(new DateOnly(2026, 11, 3), 0, 0, 0, 0, 0),
            ], Truncated: true));

        var model = await sutProvider.Sut.GetActivity(orgId, new GovernanceActivityRequestModel());

        Assert.Equal("day", model.Bucket);
        Assert.True(model.Truncated);
        var points = model.Data.ToList();
        Assert.Equal(2, points.Count);
        Assert.Equal(new DateOnly(2026, 11, 2), points[0].Date);
        Assert.Equal((3, 2, 1, 0, 1),
            (points[0].Requested, points[0].Approved, points[0].Denied, points[0].Expired, points[0].Canceled));
    }

    [Theory, BitAutoData]
    public async Task GetRuleChanges_MapsKindsAndDatesAndCarriesNoActor(
        Guid orgId, SutProvider<GovernanceEndpointsHandler> sutProvider)
    {
        var ruleId = Guid.NewGuid();
        sutProvider.GetDependency<IListGovernanceRuleChangesQuery>().ListAsync(orgId, null, null, 0, 100)
            .Returns(new GovernanceRuleChangesPage(
                new GovernancePage<GovernanceRuleChange>(
                    [new GovernanceRuleChange(ruleId, AccessAuditEventKind.RuleDeleted,
                        new DateTime(2026, 11, 2, 9, 0, 0, DateTimeKind.Unspecified))], 1, null),
                Truncated: true));

        var model = await sutProvider.Sut.GetRuleChanges(orgId, new GovernanceRuleChangesRequestModel());

        var row = Assert.Single(model.Data);
        Assert.Equal(ruleId, row.RuleId);
        Assert.Equal("ruleDeleted", row.Kind);
        Assert.Equal(DateTimeKind.Utc, row.Date.Kind);
        Assert.True(model.Truncated);

        // Ids, kind and date only: no property can carry the acting user.
        var properties = typeof(Bit.Services.Pam.Governance.Api.Models.Response.GovernanceRuleChangeResponseModel)
            .GetProperties().Select(p => p.Name).Order().ToList();
        Assert.Equal(new[] { "Date", "Kind", "Object", "RuleId" }, properties);
    }
}
