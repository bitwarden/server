using Bit.Pam.Enums;
using Bit.Services.Pam.Governance.Api.Endpoints.Handlers;
using Bit.Services.Pam.Governance.Api.Models.Request;
using Bit.Services.Pam.Governance.Models;
using Bit.Services.Pam.Governance.Queries.Interfaces;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using Xunit;

namespace Bit.Services.Pam.Test.Governance.Api;

[SutProviderCustomize]
public class GovernanceEndpointsHandlerTests
{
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
