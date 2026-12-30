using Bit.Core.AdminConsole.Enums;
using Bit.Core.Billing.Enums;
using Bit.Seeder.Data.Enums;
using Bit.Seeder.Options;
using Bit.Seeder.Pipeline;
using Bit.Seeder.Steps;
using Bit.SeederApi.IntegrationTest.Steps;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Pipeline;

public class RecipeOrchestratorTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void EnsureOwnerEmailUnique_NullOrWhitespaceOverride_DoesNotInvokePredicate(string? override_)
    {
        var predicateCalled = false;
        RecipeOrchestrator.EnsureOwnerEmailUnique(
            override_,
            manglingEnabled: false,
            email =>
            {
                predicateCalled = true;
                return true;
            });

        Assert.False(predicateCalled);
    }

    [Fact]
    public void EnsureOwnerEmailUnique_ManglingEnabled_SkipsCheck()
    {
        // When mangling is on, the per-run unique tag prevents collisions, so the
        // pre-flight check is unnecessary even if the override email exists.
        var predicateCalled = false;

        RecipeOrchestrator.EnsureOwnerEmailUnique(
            "would-collide@bw.example",
            manglingEnabled: true,
            email =>
            {
                predicateCalled = true;
                return true;
            });

        Assert.False(predicateCalled);
    }

    [Fact]
    public void EnsureOwnerEmailUnique_NoCollision_DoesNotThrow()
    {
        RecipeOrchestrator.EnsureOwnerEmailUnique(
            "fresh@bw.example",
            manglingEnabled: false,
            email => false);
    }

    [Fact]
    public void EnsureOwnerEmailUnique_Collision_ThrowsInvalidOperationException()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            RecipeOrchestrator.EnsureOwnerEmailUnique(
                "existing@bw.example",
                manglingEnabled: false,
                email => true));

        Assert.Contains("existing@bw.example", ex.Message);
        Assert.Contains("--mangle", ex.Message);
    }

    [Fact]
    public void EnsureOwnerEmailUnique_PassesOverrideEmailToPredicate()
    {
        string? capturedEmail = null;

        RecipeOrchestrator.EnsureOwnerEmailUnique(
            "specific@bw.example",
            manglingEnabled: false,
            email =>
            {
                capturedEmail = email;
                return false;
            });

        Assert.Equal("specific@bw.example", capturedEmail);
    }

    [Fact]
    public void RegisterRecipe_WithRegion_GeneratorUsesRegion()
    {
        var services = new ServiceCollection();
        var options = new OrganizationVaultOptions
        {
            Name = "Region Org",
            Domain = "region.example",
            Users = 1,
            Region = GeographicRegion.Europe
        };

        var recipeName = RecipeOrchestrator.RegisterRecipe(options, services);

        using var provider = services.BuildServiceProvider();
        var initGenerator = provider.GetKeyedServices<OrderedStep>(recipeName)
            .Select(s => s.Inner)
            .OfType<InitGeneratorStep>()
            .Single();
        var context = new SeederContext(provider);
        initGenerator.Execute(context);

        Assert.Equal("AB 10 11 12 C", context.RequireGenerator().Identity.GenerateByIndex(0).SSN);
    }

    [Fact]
    public void RegisterRecipe_MoreMachineAccountsThanTheLimit_ThrowsBeforeAddingSteps()
    {
        var services = new ServiceCollection();
        var options = new OrganizationVaultOptions
        {
            Name = "Agents Org",
            Domain = "agents.example",
            Users = 1,
            MachineAccounts = 61,
            Overrides = new OrganizationOverrides
            {
                SecretsManager = new SecretsManagerOptions { MachineAccountLimit = 60 }
            }
        };

        var ex = Assert.Throws<InvalidOperationException>(() => RecipeOrchestrator.RegisterRecipe(options, services));

        Assert.Contains("asks for 61 machine accounts, but its limit is 60", ex.Message);
        Assert.Empty(services);
    }

    [Fact]
    public void RegisterRecipe_MoreProjectsThanTheFreePlanAllows_ThrowsBeforeAddingSteps()
    {
        var services = new ServiceCollection();
        var options = new OrganizationVaultOptions
        {
            Name = "Free Org",
            Domain = "free.example",
            Users = 1,
            PlanType = PlanType.Free,
            Projects = 4,
            Overrides = new OrganizationOverrides { SecretsManager = new SecretsManagerOptions() }
        };

        var ex = Assert.Throws<InvalidOperationException>(() => RecipeOrchestrator.RegisterRecipe(options, services));

        Assert.Contains("asks for 4 Secrets Manager projects, but the Free plan allows 3", ex.Message);
        Assert.Empty(services);
    }

    [Fact]
    public void RegisterRecipe_WithPolicies_AddsPoliciesStep()
    {
        var step = Assert.Single(RegisteredPolicySteps([(PolicyType.SingleOrg, true, null)]));
        var context = SeederStepTestHelpers.NewContext(new SeederSettings());
        SeederStepTestHelpers.PreloadOrganization(context);

        step.Execute(context);

        var policy = Assert.Single(context.Policies);
        Assert.Equal(PolicyType.SingleOrg, policy.Type);
        Assert.True(policy.Enabled);
    }

    [Fact]
    public void RegisterRecipe_WithoutPolicies_AddsNoPoliciesStep() => Assert.Empty(RegisteredPolicySteps([]));

    private static List<CreatePoliciesStep> RegisteredPolicySteps(
        IReadOnlyList<(PolicyType Type, bool Enabled, string? Data)> policies)
    {
        var services = new ServiceCollection();
        var recipeName = RecipeOrchestrator.RegisterRecipe(
            new OrganizationVaultOptions
            {
                Name = "Policy Org",
                Domain = "policy.example",
                Users = 1,
                Policies = policies
            },
            services);

        using var provider = services.BuildServiceProvider();
        return provider.GetKeyedServices<OrderedStep>(recipeName)
            .Select(s => s.Inner)
            .OfType<CreatePoliciesStep>()
            .ToList();
    }
}
