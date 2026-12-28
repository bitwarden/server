using Bit.Services.Pam.Governance.Logic;
using Xunit;
using static Bit.Services.Pam.Test.Governance.GovernanceTestData;

namespace Bit.Services.Pam.Test.Governance.Logic;

public class GovernanceCoverageCalculatorTests
{
    // Shared collections 1 (gated), 2 and 3 (ungated); 9 is a default user collection, which no rule lists.
    private const byte Gated = 1, Bare = 2, AlsoBare = 3, MyItems = 9;

    [Fact]
    public void Calculate_CountsSharedCollections_WithoutDefaultUserCollections()
    {
        var inventory = Inventory(
            rules: [Rule(100, enabled: true, Gated)],
            sharedCollections: [Gated, Bare, AlsoBare],
            ciphers: new() { [20] = [MyItems] });

        var coverage = GovernanceCoverageCalculator.Calculate(inventory);

        Assert.Equal(3, coverage.CollectionsTotal);
        Assert.Equal(1, coverage.CollectionsGated);
        Assert.Equal(2, coverage.CollectionsUngated);
    }

    [Fact]
    public void Calculate_CountsAnItemAsGated_OnlyWhenEveryCollectionItIsInIsGated()
    {
        var inventory = Inventory(
            rules: [Rule(100, enabled: true, Gated)],
            sharedCollections: [Gated, Bare, AlsoBare],
            ciphers: new()
            {
                [20] = [Gated],            // gated
                [21] = [Gated],            // gated
                [22] = [Gated],            // gated
                [23] = [Gated],            // gated
                [24] = [Gated, Bare],      // gapped
                [25] = [Gated, AlsoBare],  // gapped
                [26] = [Bare],             // ungated only
                [27] = [AlsoBare],         // ungated only
                [28] = [Bare, AlsoBare],   // ungated only
                [29] = [],                 // in no collection
            });

        var coverage = GovernanceCoverageCalculator.Calculate(inventory);

        Assert.Equal(9, coverage.ItemsTotal);
        Assert.Equal(4, coverage.ItemsGated);
        Assert.Equal(5, coverage.ItemsUngated);
        Assert.Equal(2, coverage.ItemsGapped);
    }

    [Fact]
    public void Calculate_AnItemInAGatedCollectionAndADefaultUserCollection_IsGapped()
    {
        var inventory = Inventory(
            rules: [Rule(100, enabled: true, Gated)],
            sharedCollections: [Gated],
            ciphers: new() { [20] = [Gated, MyItems] });

        var coverage = GovernanceCoverageCalculator.Calculate(inventory);

        Assert.Equal((1, 0, 1, 1), (coverage.ItemsTotal, coverage.ItemsGated, coverage.ItemsUngated, coverage.ItemsGapped));
    }

    [Fact]
    public void Calculate_AnItemOnlyInDefaultUserCollections_IsInNoItemCount()
    {
        var inventory = Inventory(
            rules: [Rule(100, enabled: true, Gated)],
            sharedCollections: [Gated],
            ciphers: new() { [20] = [MyItems], [21] = [Gated] });

        var coverage = GovernanceCoverageCalculator.Calculate(inventory);

        Assert.Equal((1, 1, 0, 0), (coverage.ItemsTotal, coverage.ItemsGated, coverage.ItemsUngated, coverage.ItemsGapped));
    }

    [Fact]
    public void Calculate_AnItemInNoCollection_IsInNoItemCount()
    {
        var inventory = Inventory(
            rules: [Rule(100, enabled: true, Gated)],
            sharedCollections: [Gated],
            ciphers: new() { [20] = [] });

        var coverage = GovernanceCoverageCalculator.Calculate(inventory);

        Assert.Equal((0, 0, 0, 0), (coverage.ItemsTotal, coverage.ItemsGated, coverage.ItemsUngated, coverage.ItemsGapped));
    }

    [Fact]
    public void Calculate_EveryRuleDisabled_GatesNothing_AndCountsNoEnabledRule()
    {
        var inventory = Inventory(
            rules: [Rule(100, enabled: false, Gated), Rule(101, enabled: false, Bare)],
            sharedCollections: [Gated, Bare],
            ciphers: new() { [20] = [Gated], [21] = [Gated, Bare] });

        var coverage = GovernanceCoverageCalculator.Calculate(inventory);

        Assert.Equal(0, coverage.RulesEnabled);
        Assert.Equal(0, coverage.CollectionsGated);
        Assert.Equal(2, coverage.CollectionsUngated);
        Assert.Equal((2, 0, 2, 0), (coverage.ItemsTotal, coverage.ItemsGated, coverage.ItemsUngated, coverage.ItemsGapped));
    }

    [Fact]
    public void Calculate_CountsOnlyEnabledRules()
    {
        var inventory = Inventory(
            rules: [Rule(100, enabled: true, Gated), Rule(101, enabled: false, Bare), Rule(102, enabled: true)],
            sharedCollections: [Gated, Bare],
            ciphers: new());

        Assert.Equal(2, GovernanceCoverageCalculator.Calculate(inventory).RulesEnabled);
    }

    [Fact]
    public void Calculate_AnEnabledRuleWithNoCollections_IsCounted_ButGatesNothing()
    {
        var inventory = Inventory(
            rules: [Rule(100, enabled: true)],
            sharedCollections: [Bare],
            ciphers: new() { [20] = [Bare] });

        var coverage = GovernanceCoverageCalculator.Calculate(inventory);

        Assert.Equal(1, coverage.RulesEnabled);
        Assert.Equal(0, coverage.CollectionsGated);
        Assert.Equal(0, coverage.ItemsGated);
    }

    [Fact]
    public void Calculate_EmptyOrganization_IsAllZero()
    {
        var coverage = GovernanceCoverageCalculator.Calculate(Inventory(rules: [], sharedCollections: [], ciphers: new()));

        Assert.Equal(0, coverage.CollectionsTotal);
        Assert.Equal(0, coverage.CollectionsGated);
        Assert.Equal(0, coverage.CollectionsUngated);
        Assert.Equal(0, coverage.ItemsTotal);
        Assert.Equal(0, coverage.ItemsGated);
        Assert.Equal(0, coverage.ItemsUngated);
        Assert.Equal(0, coverage.ItemsGapped);
        Assert.Equal(0, coverage.RulesEnabled);
    }

    [Fact]
    public void Calculate_GatedAndUngatedPartitionTheTotals_AndGappedIsASubsetOfUngated()
    {
        var inventory = Inventory(
            rules: [Rule(100, enabled: true, Gated), Rule(101, enabled: false, Bare)],
            sharedCollections: [Gated, Bare, AlsoBare],
            ciphers: new()
            {
                [20] = [Gated],
                [21] = [Gated, Bare],
                [22] = [Bare],
                [23] = [Gated, MyItems],
                [24] = [AlsoBare, MyItems],
                [25] = [],
            });

        var coverage = GovernanceCoverageCalculator.Calculate(inventory);

        Assert.Equal(coverage.CollectionsTotal, coverage.CollectionsGated + coverage.CollectionsUngated);
        Assert.Equal(coverage.ItemsTotal, coverage.ItemsGated + coverage.ItemsUngated);
        Assert.InRange(coverage.ItemsGapped, 0, coverage.ItemsUngated);
    }
}
