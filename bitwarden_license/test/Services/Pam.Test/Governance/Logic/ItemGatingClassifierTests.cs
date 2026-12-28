using Bit.Services.Pam.Governance.Logic;
using Bit.Services.Pam.Governance.Models;
using Xunit;
using static Bit.Services.Pam.Test.Governance.GovernanceTestData;

namespace Bit.Services.Pam.Test.Governance.Logic;

public class ItemGatingClassifierTests
{
    [Theory]
    [InlineData(new byte[] { }, ItemGating.NotCounted)]
    [InlineData(new byte[] { 8, 9 }, ItemGating.NotCounted)]
    [InlineData(new byte[] { 2 }, ItemGating.Ungated)]
    [InlineData(new byte[] { 1 }, ItemGating.Gated)]
    [InlineData(new byte[] { 1, 8 }, ItemGating.Gated)]
    [InlineData(new byte[] { 1, 2 }, ItemGating.Gapped)]
    [InlineData(new byte[] { 1, 9 }, ItemGating.Gapped)]
    public void Classify_UsesEveryCollectionButCountsOnlyItemsInASharedOne(byte[] collections, ItemGating expected)
    {
        // Shared collections 1 and 2; 8 and 9 are default user collections. 1 and 8 are governed.
        var governed = new GovernedCollections([Rule(20, enabled: true, 1, 8)]);

        var gating = ItemGatingClassifier.Classify(
            governed, [.. collections.Select(Id)], new HashSet<Guid> { Id(1), Id(2) });

        Assert.Equal(expected, gating);
    }
}
