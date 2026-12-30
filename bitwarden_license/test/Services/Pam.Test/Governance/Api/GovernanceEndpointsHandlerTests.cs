using Bit.Services.Pam.Governance.Api.Endpoints.Handlers;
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
    public async Task GetSummary_MapsTheCoverage_IncludingTheUngatedCounts(
        Guid orgId, SutProvider<GovernanceEndpointsHandler> sutProvider)
    {
        sutProvider.GetDependency<IGetGovernanceSummaryQuery>().GetAsync(orgId)
            .Returns(new GovernanceCoverage(
                CollectionsTotal: 3, CollectionsGated: 1, ItemsTotal: 9, ItemsGated: 4, ItemsGapped: 2, RulesEnabled: 2));

        var model = await sutProvider.Sut.GetSummary(orgId);

        Assert.Equal("governanceSummary", model.Object);
        Assert.Equal(new(3, 1, 2), model.Collections);
        Assert.Equal(new(9, 4, 5, 2), model.Items);
        Assert.Equal(new(2), model.Rules);
    }

    [Theory, BitAutoData]
    public async Task GetGatingGaps_MapsEveryGap_WithNoContinuationToken(
        Guid orgId, GatingGap gap, SutProvider<GovernanceEndpointsHandler> sutProvider)
    {
        sutProvider.GetDependency<IListGatingGapsQuery>().ListAsync(orgId).Returns([gap]);

        var model = await sutProvider.Sut.GetGatingGaps(orgId);

        Assert.Null(model.ContinuationToken);
        var item = Assert.Single(model.Data);
        Assert.Equal("governanceGatingGap", item.Object);
        Assert.Equal(gap.CipherId, item.CipherId);
        Assert.Equal(gap.GatedCollectionIds, item.GatedCollectionIds);
        Assert.Equal(gap.UngatedCollectionIds, item.UngatedCollectionIds);
        Assert.Equal(gap.GatingRuleIds, item.GatingRuleIds);
    }
}
