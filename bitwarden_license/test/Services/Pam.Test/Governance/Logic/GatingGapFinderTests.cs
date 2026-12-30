using Bit.Pam.Models;
using Bit.Services.Pam.Governance.Logic;
using Bit.Services.Pam.Governance.Models;
using Xunit;
using static Bit.Services.Pam.Test.Governance.GovernanceTestData;

namespace Bit.Services.Pam.Test.Governance.Logic;

public class GatingGapFinderTests
{
    // Collections 1 and 2 are governed by enabled rule 10; 3 and 4 are ungoverned; 5 is listed only by disabled rule 11.
    private static readonly IReadOnlyList<AccessRuleDetails> _rules =
    [
        Rule(10, enabled: true, 1, 2),
        Rule(11, enabled: false, 5),
    ];

    private static IReadOnlyList<GatingGap> Find(
        Dictionary<byte, byte[]> ciphers, IEnumerable<AccessRuleDetails>? rules = null) =>
        GatingGapFinder.Find(Inventory(rules ?? _rules, [1, 2, 3, 4, 5], ciphers));

    [Fact]
    public void Find_ItemInOneGatedCollection_IsNotAGap()
    {
        Assert.Empty(Find(new() { [100] = [1] }));
    }

    [Fact]
    public void Find_ItemInOneUngatedCollection_IsNotAGap()
    {
        Assert.Empty(Find(new() { [100] = [3] }));
    }

    [Fact]
    public void Find_ItemInNoCollection_IsNotAGap()
    {
        Assert.Empty(Find(new() { [100] = [] }));
    }

    [Fact]
    public void Find_TwoCollectionsUnderTheSameRule_IsNotAGap()
    {
        Assert.Empty(Find(new() { [100] = [1, 2] }));
    }

    [Fact]
    public void Find_ItemInTwoUngatedCollections_IsNotAGap()
    {
        Assert.Empty(Find(new() { [100] = [3, 4] }));
    }

    [Fact]
    public void Find_OneGatedAndOneUngated_IsAGapNamingBothSidesAndTheRule()
    {
        var gap = Assert.Single(Find(new() { [100] = [1, 3] }));

        Assert.Equal(Id(100), gap.CipherId);
        Assert.Equal([Id(1)], gap.GatedCollectionIds);
        Assert.Equal([Id(3)], gap.UngatedCollectionIds);
        Assert.Equal([Id(10)], gap.GatingRuleIds);
    }

    [Fact]
    public void Find_GatedCollectionsSharingARule_ListsTheRuleOnce()
    {
        var gap = Assert.Single(Find(new() { [100] = [1, 2, 3] }));

        Assert.Equal([Id(1), Id(2)], gap.GatedCollectionIds);
        Assert.Equal([Id(10)], gap.GatingRuleIds);
    }

    [Fact]
    public void Find_ACollectionListedOnlyByADisabledRule_CountsAsUngated()
    {
        var gap = Assert.Single(Find(new() { [100] = [1, 5] }));

        Assert.Equal([Id(5)], gap.UngatedCollectionIds);
    }

    [Fact]
    public void Find_OnlyADisabledRule_HasNoGatedSideSoNoGap()
    {
        Assert.Empty(Find(new() { [100] = [5, 3] }));
    }

    [Fact]
    public void Find_AllRulesDisabled_FindsNothing()
    {
        Assert.Empty(Find(new() { [100] = [1, 3] }, [Rule(10, enabled: false, 1, 2)]));
    }

    [Fact]
    public void Find_ItemsAcrossTwoRules_ListsEachGatingRule()
    {
        var rules = new[] { Rule(10, enabled: true, 1), Rule(12, enabled: true, 2) };

        var gap = Assert.Single(Find(new() { [100] = [1, 2, 4] }, rules));

        Assert.Equal([Id(10), Id(12)], gap.GatingRuleIds);
    }

    [Fact]
    public void Find_OrdersGapsByItemId()
    {
        var gaps = Find(new() { [102] = [1, 3], [100] = [2, 4], [101] = [1, 4] });

        Assert.Equal([Id(100), Id(101), Id(102)], gaps.Select(g => g.CipherId));
    }

    [Fact]
    public void Find_DefaultUserCollectionCountsAsAPath()
    {
        // 9 is a default user collection: not a shared collection, but still a way to reach the item.
        var inventory = Inventory(_rules, [1, 2, 3, 4, 5], new() { [100] = [1, 9] });

        var gap = Assert.Single(GatingGapFinder.Find(inventory));

        Assert.Equal([Id(9)], gap.UngatedCollectionIds);
    }

    [Fact]
    public void Find_ItemOnlyInDefaultUserCollections_IsNotAGap()
    {
        // 8 and 9 are default user collections; a rule governs 8, but there is no shared collection.
        Assert.Empty(Find(new() { [100] = [8, 9] }, [Rule(13, enabled: true, 8)]));
    }

    [Fact]
    public void Find_GapCountMatchesTheSummary()
    {
        // 8 and 9 are default user collections, so item 105 has no shared collection and neither side counts it.
        var inventory = Inventory([.. _rules, Rule(13, enabled: true, 8)], [1, 2, 3, 4], new()
        {
            [100] = [1],
            [101] = [1, 3],
            [102] = [2, 4],
            [103] = [3],
            [104] = [1, 9],
            [105] = [8, 9],
        });

        Assert.Equal(
            GovernanceCoverageCalculator.Calculate(inventory).ItemsGapped,
            GatingGapFinder.Find(inventory).Count);
    }
}
