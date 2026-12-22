using Bit.Core.Billing.Enums;
using Bit.Seeder.Data.Enums;
using Bit.Seeder.Options;
using Bit.Seeder.Pipeline;
using Bit.Seeder.Steps;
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
    public void RegisterRecipe_SecretsManagerOnFamiliesPlan_Throws()
    {
        var options = WithSecretsManager(users: 1, planType: PlanType.FamiliesAnnually);

        var ex = Assert.Throws<InvalidOperationException>(
            () => RecipeOrchestrator.RegisterRecipe(options, new ServiceCollection()));

        Assert.Contains("FamiliesAnnually plan has no Secrets Manager", ex.Message);
    }

    [Fact]
    public void RegisterRecipe_SmSeatsAboveOrganizationSeats_Throws()
    {
        var options = WithSecretsManager(users: 9, smSeats: 11);

        var ex = Assert.Throws<InvalidOperationException>(
            () => RecipeOrchestrator.RegisterRecipe(options, new ServiceCollection()));

        Assert.Contains("organization's 10 seats", ex.Message);
    }

    [Fact]
    public void RegisterRecipe_SmSeatsBelowSeatOccupants_Throws()
    {
        var options = WithSecretsManager(users: 20, smSeats: 19);

        var ex = Assert.Throws<InvalidOperationException>(
            () => RecipeOrchestrator.RegisterRecipe(options, new ServiceCollection()));

        Assert.Contains("20 members", ex.Message);
    }

    [Fact]
    public void RegisterRecipe_SmSeatsEqualToSeatOccupants_RegistersRecipe()
    {
        // 20 users with the realistic mix plus the owner: one of the 21 is Revoked and holds no seat.
        var options = WithSecretsManager(users: 20, smSeats: 20);
        var services = new ServiceCollection();

        var recipeName = RecipeOrchestrator.RegisterRecipe(options, services);

        Assert.Contains(services, d => d.IsKeyedService && Equals(d.ServiceKey, recipeName));
    }

    [Fact]
    public void RegisterRecipe_MachineAccountLimitBelowPlanBase_Throws()
    {
        var options = WithSecretsManager(users: 1, machineAccountLimit: 49);

        var ex = Assert.Throws<InvalidOperationException>(
            () => RecipeOrchestrator.RegisterRecipe(options, new ServiceCollection()));

        Assert.Contains("base of 50", ex.Message);
    }

    [Fact]
    public void RegisterRecipe_SecretsManagerOnFreeWithTwoUsers_Throws()
    {
        var options = WithSecretsManager(users: 2, planType: PlanType.Free);

        var ex = Assert.Throws<InvalidOperationException>(
            () => RecipeOrchestrator.RegisterRecipe(options, new ServiceCollection()));

        Assert.Contains("(2)", ex.Message);
        Assert.Contains("3 members", ex.Message);
    }

    [Theory]
    [InlineData(4, 5, null)]
    [InlineData(1, null, 100)]
    public void RegisterRecipe_FreePlanAboveFixedLimits_Throws(int users, int? smSeats, int? machineAccountLimit)
    {
        var options = WithSecretsManager(users, PlanType.Free, smSeats, machineAccountLimit);

        var ex = Assert.Throws<InvalidOperationException>(
            () => RecipeOrchestrator.RegisterRecipe(options, new ServiceCollection()));

        Assert.Contains("fixed limits of 2 Secrets Manager seats and 3 machine accounts", ex.Message);
    }

    private static OrganizationVaultOptions WithSecretsManager(
        int users,
        PlanType planType = PlanType.EnterpriseAnnually,
        int? smSeats = null,
        int? machineAccountLimit = null) => new()
        {
            Name = "SM Org",
            Domain = "sm.example",
            Users = users,
            RealisticStatusMix = true,
            PlanType = planType,
            SecretsManager = new SecretsManagerOptions { Seats = smSeats, MachineAccountLimit = machineAccountLimit }
        };
}
