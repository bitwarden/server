using Bit.Admin.Auth.Controllers;
using Bit.Admin.Billing.Filters;
using Bit.Admin.Controllers;
using Bit.Admin.Providers.Controllers;
using Bit.Core.Billing.Filters;

namespace Bit.Admin.Test.Billing;

public class RequirePaymentProcessorGuardTests
{
    [Fact]
    public void ProvidersController_IsGuarded()
    {
        Assert.True(typeof(ProvidersController).IsDefined(typeof(RequirePaymentProcessorPortalAttribute), inherit: true));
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
    public void ToolsPromoteProviderServiceUser_IsGuarded()
    {
        AssertActionGuarded(typeof(ToolsController), nameof(ToolsController.PromoteProviderServiceUser));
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
            .Where(method => method.Name is nameof(ToolsController.GenerateLicense)
                or nameof(ToolsController.PromoteProviderServiceUser))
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
}
