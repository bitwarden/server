using Bit.Admin.Auth.Controllers;
using Bit.Admin.Billing.Filters;
using Bit.Admin.Controllers;
using Bit.Admin.Providers.Controllers;
using Bit.Core.Billing.Filters;

namespace Bit.Admin.Test.Billing;

public class RequirePaymentProcessorGuardTests
{
    [Fact]
    public void ProvidersController_IsNotGuardedAtClassLevel()
    {
        Assert.False(typeof(ProvidersController).IsDefined(typeof(RequirePaymentProcessorPortalAttribute), inherit: true));
    }

    [Theory]
    [InlineData(nameof(ProvidersController.CreateMsp))]
    [InlineData(nameof(ProvidersController.CreateBusinessUnit))]
    public void ProvidersStripeActions_AreGuarded(string actionName)
    {
        AssertActionGuarded(typeof(ProvidersController), actionName);
    }

    [Theory]
    [InlineData(nameof(ProvidersController.Index))]
    [InlineData(nameof(ProvidersController.View))]
    [InlineData(nameof(ProvidersController.Create))]
    [InlineData(nameof(ProvidersController.CreateReseller))]
    [InlineData(nameof(ProvidersController.Edit))]
    [InlineData(nameof(ProvidersController.Cancel))]
    [InlineData(nameof(ProvidersController.ResendInvite))]
    [InlineData(nameof(ProvidersController.AddExistingOrganization))]
    [InlineData(nameof(ProvidersController.CreateOrganization))]
    [InlineData(nameof(ProvidersController.Delete))]
    [InlineData(nameof(ProvidersController.DeleteInitiation))]
    public void ProvidersResellerPathActions_AreNotGuarded(string actionName)
    {
        AssertActionNotGuarded(typeof(ProvidersController), actionName);
    }

    [Fact]
    public void ProviderOrganizationsController_IsGuarded()
    {
        Assert.True(typeof(ProviderOrganizationsController).IsDefined(typeof(RequirePaymentProcessorPortalAttribute), inherit: true));
    }

    [Fact]
    public void ToolsGenerateLicense_IsGuarded()
    {
        AssertActionGuarded(typeof(ToolsController), nameof(ToolsController.GenerateLicense));
    }

    [Fact]
    public void ToolsPromoteProviderServiceUser_IsNotGuarded()
    {
        AssertActionNotGuarded(typeof(ToolsController), nameof(ToolsController.PromoteProviderServiceUser));
    }

    [Fact]
    public void SalesAssistedTrialController_IsGuarded()
    {
        Assert.True(typeof(SalesAssistedTrialController).IsDefined(typeof(RequirePaymentProcessorPortalAttribute), inherit: true));
    }

    [Fact]
    public void PortalSurfaces_DoNotUseTheThrowingAttribute()
    {
        var actions = typeof(ToolsController).GetMethods()
            .Where(method => method.Name is nameof(ToolsController.GenerateLicense))
            .Concat(typeof(ProvidersController).GetMethods()
                .Where(method => method.Name is nameof(ProvidersController.CreateMsp)
                    or nameof(ProvidersController.CreateBusinessUnit)))
            .ToList();

        Assert.NotEmpty(actions);
        Assert.All(actions, method =>
            Assert.False(method.IsDefined(typeof(RequirePaymentProcessorAttribute), inherit: true),
                $"{method.DeclaringType!.Name}.{method.Name} still uses [RequirePaymentProcessor]"));
        Assert.False(typeof(SalesAssistedTrialController).IsDefined(typeof(RequirePaymentProcessorAttribute), inherit: true));
        Assert.False(typeof(ProvidersController).IsDefined(typeof(RequirePaymentProcessorAttribute), inherit: true));
        Assert.False(typeof(ProviderOrganizationsController).IsDefined(typeof(RequirePaymentProcessorAttribute), inherit: true));
    }

    private static void AssertActionGuarded(Type controller, string actionName)
    {
        var methods = controller.GetMethods().Where(method => method.Name == actionName).ToList();
        Assert.NotEmpty(methods);
        Assert.All(methods, method =>
            Assert.True(method.IsDefined(typeof(RequirePaymentProcessorPortalAttribute), inherit: true),
                $"{controller.Name}.{actionName} is missing [RequirePaymentProcessorPortal]"));
    }

    private static void AssertActionNotGuarded(Type controller, string actionName)
    {
        var methods = controller.GetMethods().Where(method => method.Name == actionName).ToList();
        Assert.NotEmpty(methods);
        Assert.All(methods, method =>
            Assert.False(method.IsDefined(typeof(RequirePaymentProcessorPortalAttribute), inherit: true),
                $"{controller.Name}.{actionName} should not carry [RequirePaymentProcessorPortal]"));
    }
}
