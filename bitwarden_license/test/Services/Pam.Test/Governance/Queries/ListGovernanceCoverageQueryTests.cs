using Bit.Pam.Models;
using Bit.Pam.Repositories;
using Bit.Services.Pam.Governance.Models;
using Bit.Services.Pam.Governance.Queries;
using Bit.Services.Pam.Governance.Services;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;
using static Bit.Services.Pam.Test.Governance.GovernanceTestData;

namespace Bit.Services.Pam.Test.Governance.Queries;

[SutProviderCustomize]
public class ListGovernanceCoverageQueryTests
{
    private static SutProvider<ListGovernanceCoverageQuery> Setup(
        Guid organizationId, GovernanceInventory inventory, bool credentialAccessIncluded = true,
        params byte[] sensitiveCiphers)
    {
        var sutProvider = new SutProvider<ListGovernanceCoverageQuery>().WithFakeTimeProvider().Create();
        sutProvider.GetDependency<FakeTimeProvider>().SetUtcNow(Now);
        sutProvider.GetDependency<IGovernanceInventoryLoader>().LoadAsync(organizationId).Returns(inventory);
        sutProvider.GetDependency<IPamRotationConfigRepository>()
            .GetManyDetailsByOrganizationIdAsync(organizationId).Returns([new PamRotationConfigDetails()]);
        sutProvider.GetDependency<IGovernanceSensitivityReader>()
            .ReadAsync(organizationId, Now.AddDays(-30), Now, Arg.Any<IEnumerable<PamRotationConfigDetails>>())
            .Returns(new GovernanceSensitiveItems(sensitiveCiphers.Select(Id).ToHashSet(), credentialAccessIncluded));
        return sutProvider;
    }

    private static GovernanceInventory Org() => Inventory(
        [Rule(10, true, 1), Rule(11, false, 3)],
        [1, 2, 3, 4],
        new() { [100] = [2], [101] = [2], [102] = [3], [103] = [1] });

    [Theory, BitAutoData]
    public async Task ListAsync_ReturnsEveryCollectionMostSensitiveFirst(Guid organizationId)
    {
        var sutProvider = Setup(organizationId, Org(), true, 102);

        var result = await sutProvider.Sut.ListAsync(organizationId, null, null, false, 0, 100);

        Assert.Equal(4, result.Page.TotalCount);
        Assert.Equal([Id(3), Id(2), Id(1), Id(4)], result.Page.Items.Select(c => c.CollectionId));
        var disabledOnly = result.Page.Items.Single(c => c.CollectionId == Id(3));
        Assert.True(disabledOnly.CoveredOnlyByDisabledRule);
        Assert.Equal(1, disabledOnly.SensitiveItemCount);
        Assert.True(result.CredentialAccessIncluded);
    }

    [Theory, BitAutoData]
    public async Task ListAsync_UngovernedOnly_DropsGovernedCollectionsAndCountsTheRest(Guid organizationId)
    {
        var sutProvider = Setup(organizationId, Org());

        var result = await sutProvider.Sut.ListAsync(organizationId, null, null, true, 0, 100);

        Assert.Equal(3, result.Page.TotalCount);
        Assert.DoesNotContain(result.Page.Items, c => c.Governed);
    }

    [Theory, BitAutoData]
    public async Task ListAsync_Pages(Guid organizationId)
    {
        var sutProvider = Setup(organizationId, Org());

        var first = await sutProvider.Sut.ListAsync(organizationId, null, null, false, 0, 3);
        var second = await sutProvider.Sut.ListAsync(organizationId, null, null, false, first.Page.NextOffset!.Value, 3);

        Assert.Equal(3, first.Page.Items.Count);
        Assert.Equal(3, first.Page.NextOffset);
        Assert.Single(second.Page.Items);
        Assert.Null(second.Page.NextOffset);
        Assert.Empty(first.Page.Items.Select(c => c.CollectionId).Intersect(second.Page.Items.Select(c => c.CollectionId)));
    }

    [Theory, BitAutoData]
    public async Task ListAsync_FlagsAnIncompleteCredentialAccessRead(Guid organizationId)
    {
        var sutProvider = Setup(organizationId, Org(), credentialAccessIncluded: false);

        var result = await sutProvider.Sut.ListAsync(organizationId, null, null, false, 0, 100);

        Assert.False(result.CredentialAccessIncluded);
    }
}
