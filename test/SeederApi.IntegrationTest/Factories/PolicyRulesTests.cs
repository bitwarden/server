using System.Runtime.CompilerServices;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.PolicyUpdateEvents.Interfaces;
using Bit.Seeder.Factories;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Factories;

public class PolicyRulesTests
{
    [Fact]
    public void RequiresSingleOrg_MatchesServerPolicyHandlers()
    {
        // Uninitialized instances: the handlers' constructor dependencies aren't needed to read these properties.
        var handlers = typeof(IEnforceDependentPoliciesEvent).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && t.IsAssignableTo(typeof(IEnforceDependentPoliciesEvent)))
            .Select(t => (IEnforceDependentPoliciesEvent)RuntimeHelpers.GetUninitializedObject(t))
            .ToList();

        Assert.All(handlers, h => Assert.Equal([PolicyType.SingleOrg], h.RequiredPolicies));
        Assert.Equal(handlers.Select(h => h.Type).Order(), PolicyRules.RequiresSingleOrg.Order());
    }

    [Fact]
    public void FindMissingSingleOrg_WithoutSingleOrg_ReturnsPoliciesThatNeedIt() =>
        Assert.Equal(
            [PolicyType.ResetPassword],
            PolicyRules.FindMissingSingleOrg([PolicyType.MasterPassword, PolicyType.ResetPassword]));

    [Fact]
    public void FindMissingSingleOrg_WithSingleOrg_ReturnsEmpty() =>
        Assert.Empty(PolicyRules.FindMissingSingleOrg([PolicyType.ResetPassword, PolicyType.SingleOrg]));

    [Fact]
    public void WithSingleOrg_PolicyNeedsIt_PutsSingleOrgFirst() =>
        Assert.Equal(
            [PolicyType.SingleOrg, PolicyType.ResetPassword, PolicyType.RequireSso],
            PolicyRules.WithSingleOrg([PolicyType.ResetPassword, PolicyType.RequireSso]));

    [Fact]
    public void WithSingleOrg_NoPolicyNeedsIt_ReturnsSamePolicies() =>
        Assert.Equal([PolicyType.MasterPassword], PolicyRules.WithSingleOrg([PolicyType.MasterPassword]));

    [Fact]
    public void WithSingleOrg_AlreadyListed_DoesNotRepeatIt() =>
        Assert.Equal(
            [PolicyType.SingleOrg, PolicyType.RequireSso],
            PolicyRules.WithSingleOrg([PolicyType.SingleOrg, PolicyType.RequireSso]));

    [Theory]
    [InlineData("singleOrg")]
    [InlineData("SINGLEORG")]
    public void TryParseName_AnyCase_Parses(string name)
    {
        Assert.True(PolicyRules.TryParseName(name, out var type));
        Assert.Equal(PolicyType.SingleOrg, type);
    }

    [Theory]
    [InlineData("3")]
    [InlineData("require2fa")]
    [InlineData("")]
    public void TryParseName_NumberOrUnknown_ReturnsFalse(string name) =>
        Assert.False(PolicyRules.TryParseName(name, out _));

    [Fact]
    public void EnsureCanSet_TurnOnWithoutSingleOrg_Throws()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            PolicyRules.EnsureCanSet(PolicyType.ResetPassword, true, [Row(PolicyType.SingleOrg, false)]));

        Assert.Contains("ResetPassword", ex.Message);
        Assert.Contains("SingleOrg", ex.Message);
    }

    [Fact]
    public void EnsureCanSet_TurnOnWithSingleOrg_Passes() =>
        PolicyRules.EnsureCanSet(PolicyType.ResetPassword, true, [Row(PolicyType.SingleOrg, true)]);

    [Fact]
    public void EnsureCanSet_TurnOffWithoutSingleOrg_Passes() =>
        PolicyRules.EnsureCanSet(PolicyType.ResetPassword, false, []);

    [Fact]
    public void EnsureCanSet_TurnOffSingleOrgWhileNeeded_Throws()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => PolicyRules.EnsureCanSet(
            PolicyType.SingleOrg, false, [Row(PolicyType.SingleOrg, true), Row(PolicyType.RequireSso, true)]));

        Assert.Contains("RequireSso", ex.Message);
    }

    [Fact]
    public void EnsureCanSet_TurnOffSingleOrgWhenDependentIsOff_Passes() =>
        PolicyRules.EnsureCanSet(
            PolicyType.SingleOrg, false, [Row(PolicyType.SingleOrg, true), Row(PolicyType.RequireSso, false)]);

    [Fact]
    public void EnsureCanSet_UndefinedType_Throws() =>
        Assert.Throws<InvalidOperationException>(() => PolicyRules.EnsureCanSet((PolicyType)99, true, []));

    private static Policy Row(PolicyType type, bool enabled) => PolicySeeder.Create(Guid.NewGuid(), type, enabled);
}
