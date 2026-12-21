using System.Runtime.CompilerServices;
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
}
