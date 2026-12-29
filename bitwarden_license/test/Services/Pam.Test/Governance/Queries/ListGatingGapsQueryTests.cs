using Bit.Services.Pam.Governance.Models;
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
    public async Task ListAsync_ReturnsEveryGap_WithoutPaging(
        Guid organizationId, SutProvider<ListGatingGapsQuery> sutProvider)
    {
        // A large list comes back whole: nothing caps or pages it.
        IReadOnlyList<Guid> gatedAndUngated = [Id(1), Id(2)];
        sutProvider.GetDependency<IGovernanceInventoryLoader>().LoadAsync(organizationId)
            .Returns(new GovernanceInventory(
                new HashSet<Guid> { Id(1), Id(2) },
                [Rule(100, enabled: true, 1)],
                Enumerable.Range(0, 501).ToDictionary(_ => Guid.NewGuid(), _ => gatedAndUngated)));

        var gaps = await sutProvider.Sut.ListAsync(organizationId);

        Assert.Equal(501, gaps.Count);
    }
}
