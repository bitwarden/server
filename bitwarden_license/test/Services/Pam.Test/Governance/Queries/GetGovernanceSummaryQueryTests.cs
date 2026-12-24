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
public class GetGovernanceSummaryQueryTests
{
    [Theory, BitAutoData]
    public async Task GetAsync_ComputesTheCoverageOfTheOrganizationsInventory(
        Guid organizationId, SutProvider<GetGovernanceSummaryQuery> sutProvider)
    {
        sutProvider.GetDependency<IGovernanceInventoryLoader>().LoadAsync(organizationId)
            .Returns(Inventory(
                rules: [Rule(100, enabled: true, 1), Rule(101, enabled: false, 2)],
                sharedCollections: [1, 2],
                ciphers: new() { [20] = [1], [21] = [1, 2], [22] = [2] }));

        var coverage = await sutProvider.Sut.GetAsync(organizationId);

        Assert.Equal(new GovernanceCoverage(
            CollectionsTotal: 2,
            CollectionsGated: 1,
            ItemsTotal: 3,
            ItemsGated: 1,
            ItemsGapped: 1,
            RulesEnabled: 1), coverage);
        await sutProvider.GetDependency<IGovernanceInventoryLoader>().Received(1).LoadAsync(organizationId);
    }
}
