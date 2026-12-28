using Bit.Services.Pam.Governance.Logic;
using Xunit;
using static Bit.Services.Pam.Test.Governance.GovernanceTestData;

namespace Bit.Services.Pam.Test.Governance.Logic;

public class GovernedCollectionsTests
{
    [Fact]
    public void IsGoverned_ACollectionListedByAnEnabledRule_IsGoverned()
    {
        var governed = new GovernedCollections([Rule(1, enabled: true, 10, 11)]);

        Assert.True(governed.IsGoverned(Id(10)));
        Assert.True(governed.IsGoverned(Id(11)));
    }

    [Fact]
    public void IsGoverned_ACollectionListedOnlyByADisabledRule_IsNotGoverned()
    {
        var governed = new GovernedCollections([Rule(1, enabled: false, 10)]);

        Assert.False(governed.IsGoverned(Id(10)));
    }

    [Fact]
    public void IsGoverned_ACollectionListedByAnEnabledAndADisabledRule_IsGoverned()
    {
        var governed = new GovernedCollections([Rule(1, enabled: false, 10), Rule(2, enabled: true, 10)]);

        Assert.True(governed.IsGoverned(Id(10)));
    }

    [Fact]
    public void IsGoverned_ACollectionNoRuleLists_IsNotGoverned()
    {
        var governed = new GovernedCollections([Rule(1, enabled: true, 10)]);

        Assert.False(governed.IsGoverned(Id(99)));
    }

    [Fact]
    public void IsGoverned_NoRules_GovernsNothing()
    {
        var governed = new GovernedCollections([]);

        Assert.False(governed.IsGoverned(Id(10)));
    }

    [Fact]
    public void EnabledRuleIds_ReturnsOnlyTheEnabledRulesListingTheCollection()
    {
        var governed = new GovernedCollections(
            [Rule(1, enabled: true, 10), Rule(2, enabled: false, 10), Rule(3, enabled: true, 10, 11)]);

        Assert.Equal([Id(1), Id(3)], governed.EnabledRuleIds(Id(10)));
        Assert.Empty(governed.EnabledRuleIds(Id(99)));
    }
}
