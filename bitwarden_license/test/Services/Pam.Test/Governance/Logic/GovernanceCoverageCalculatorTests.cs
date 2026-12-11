using Bit.Services.Pam.Governance.Logic;
using Xunit;
using static Bit.Services.Pam.Test.Governance.GovernanceTestData;

namespace Bit.Services.Pam.Test.Governance.Logic;

public class GovernanceCoverageCalculatorTests
{
    private static readonly IReadOnlySet<Guid> _noSensitive = new HashSet<Guid>();

    [Fact]
    public void Calculate_CountsGovernedUngovernedAndDisabledOnlyCollections()
    {
        var inventory = Inventory(
            [Rule(10, true, 1, 2), Rule(11, false, 3), Rule(12, false, 2)],
            [1, 2, 3, 4],
            new());

        var coverage = GovernanceCoverageCalculator.Calculate(inventory, _noSensitive);

        Assert.Equal(4, coverage.CollectionsTotal);
        Assert.Equal(2, coverage.CollectionsGoverned);
        // 3 is listed only by a disabled rule; 2 is also listed by a disabled rule but an enabled one governs it.
        Assert.Equal(1, coverage.CollectionsCoveredOnlyByDisabledRule);
        var byId = coverage.Collections.ToDictionary(c => c.CollectionId);
        Assert.True(byId[Id(2)].Governed);
        Assert.False(byId[Id(2)].CoveredOnlyByDisabledRule);
        Assert.True(byId[Id(3)].CoveredOnlyByDisabledRule);
        Assert.False(byId[Id(4)].Governed || byId[Id(4)].CoveredOnlyByDisabledRule);
    }

    [Fact]
    public void Calculate_DefaultUserCollectionsAreNotCounted()
    {
        var inventory = Inventory([], [1], new() { [100] = [1, 9] }, otherCollections: [9]);

        var coverage = GovernanceCoverageCalculator.Calculate(inventory, _noSensitive);

        Assert.Equal(1, coverage.CollectionsTotal);
        Assert.Equal(Id(1), Assert.Single(coverage.Collections).CollectionId);
    }

    [Fact]
    public void Calculate_ItemIsGovernedWhenAnyCollectionIs_AndUnassignedItemsAreUngoverned()
    {
        var inventory = Inventory(
            [Rule(10, true, 1)],
            [1, 2],
            new() { [100] = [1], [101] = [1, 2], [102] = [2], [103] = [] });

        var coverage = GovernanceCoverageCalculator.Calculate(inventory, _noSensitive);

        Assert.Equal(4, coverage.ItemsTotal);
        Assert.Equal(2, coverage.ItemsGoverned);
    }

    [Fact]
    public void Calculate_SensitiveItems_AreCountedPerCollectionAndWhenUngoverned()
    {
        var inventory = Inventory(
            [Rule(10, true, 1)],
            [1, 2],
            new() { [100] = [1], [101] = [2], [102] = [2], [103] = [] });
        var sensitive = new HashSet<Guid> { Id(100), Id(101), Id(103), Id(250) };

        var coverage = GovernanceCoverageCalculator.Calculate(inventory, sensitive);

        // 250 is not a live item in the inventory, so it does not count.
        Assert.Equal(3, coverage.ItemsSensitive);
        Assert.Equal(2, coverage.ItemsSensitiveAndUngoverned);
        var byId = coverage.Collections.ToDictionary(c => c.CollectionId);
        Assert.Equal(1, byId[Id(1)].SensitiveItemCount);
        Assert.Equal(2, byId[Id(2)].ItemCount);
        Assert.Equal(1, byId[Id(2)].SensitiveItemCount);
    }

    [Fact]
    public void Calculate_OrdersCollectionsBySensitiveThenItemCountThenId()
    {
        var inventory = Inventory(
            [],
            [1, 2, 3, 4],
            new() { [100] = [1], [101] = [2], [102] = [2], [103] = [3], [104] = [3] });

        var coverage = GovernanceCoverageCalculator.Calculate(inventory, new HashSet<Guid> { Id(103) });

        Assert.Equal([Id(3), Id(2), Id(1), Id(4)], coverage.Collections.Select(c => c.CollectionId));
    }

    [Fact]
    public void Calculate_CountsRules()
    {
        var inventory = Inventory(
            [Rule(10, true, 1), Rule(11, true), Rule(12, false)], [1], new());

        var coverage = GovernanceCoverageCalculator.Calculate(inventory, _noSensitive);

        Assert.Equal(3, coverage.RulesTotal);
        Assert.Equal(2, coverage.RulesEnabled);
        Assert.Equal(1, coverage.RulesEnabledWithoutCollections);
    }

    [Fact]
    public void Calculate_EmptyOrganization_IsAllZero()
    {
        var coverage = GovernanceCoverageCalculator.Calculate(Inventory([], [], new()), _noSensitive);

        Assert.Equal(0, coverage.CollectionsTotal);
        Assert.Equal(0, coverage.ItemsTotal);
        Assert.Empty(coverage.Collections);
    }
}
