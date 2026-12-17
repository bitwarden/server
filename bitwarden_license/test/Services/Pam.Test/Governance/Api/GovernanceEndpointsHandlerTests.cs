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
}
