using Bit.Services.Pam.Governance.Queries;
using Bit.Services.Pam.Governance.Services;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using Xunit;
using static Bit.Services.Pam.Test.Governance.GovernanceTestData;

namespace Bit.Services.Pam.Test.Governance.Queries;

[SutProviderCustomize]
public class ListGatingGapsQueryTests
{
    [Theory, BitAutoData]
    public async Task ListAsync_PagesTheGapsByItemId(Guid organizationId, SutProvider<ListGatingGapsQuery> sutProvider)
    {
        sutProvider.GetDependency<IGovernanceInventoryLoader>().LoadAsync(organizationId).Returns(Inventory(
            [Rule(10, true, 1, 2)],
            [1, 2, 3],
            new()
            {
                [103] = [1, 3],
                [101] = [2, 3],
                [102] = [1, 2],  // fully gated: no gap
                [100] = [1, 3],
                [104] = [3],     // one collection: no gap
            }));

        var first = await sutProvider.Sut.ListAsync(organizationId, offset: 0, pageSize: 2);
        var second = await sutProvider.Sut.ListAsync(organizationId, offset: first.NextOffset!.Value, pageSize: 2);

        Assert.Equal(3, first.TotalCount);
        Assert.Equal([Id(100), Id(101)], first.Items.Select(g => g.CipherId));
        Assert.Equal([Id(103)], second.Items.Select(g => g.CipherId));
        Assert.Null(second.NextOffset);
    }

    [Theory, BitAutoData]
    public async Task ListAsync_NoGaps_IsAnEmptyPage(Guid organizationId, SutProvider<ListGatingGapsQuery> sutProvider)
    {
        sutProvider.GetDependency<IGovernanceInventoryLoader>().LoadAsync(organizationId)
            .Returns(Inventory([], [1], new() { [100] = [1] }));

        var page = await sutProvider.Sut.ListAsync(organizationId, 0, 100);

        Assert.Empty(page.Items);
        Assert.Equal(0, page.TotalCount);
        Assert.Null(page.NextOffset);
    }
}
