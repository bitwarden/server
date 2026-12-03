using Bit.Admin.Auth.Controllers;
using Bit.Admin.Billing.Filters;
using Bit.Admin.Controllers;
using Bit.Admin.Providers.Controllers;
using Bit.Core.Billing.Filters;

namespace Bit.Admin.Test.Billing;

public class RequirePaymentProcessorGuardTests
{
    [Fact]
    public void ProvidersCreateOrganization_IsGuarded()
    {
        AssertActionGuarded(typeof(ProvidersController), nameof(ProvidersController.CreateOrganization));
    }

    [Fact]
    public void ToolsGenerateLicense_IsGuarded()
    {
        AssertActionGuarded(typeof(ToolsController), nameof(ToolsController.GenerateLicense));
    }

    [Fact]
    public void SalesAssistedTrialController_IsGuarded()
    {
        Assert.True(typeof(SalesAssistedTrialController).IsDefined(typeof(RequirePaymentProcessorPortalAttribute), inherit: true));
    }

    [Fact]
    public void PortalSurfaces_DoNotUseTheThrowingAttribute()
    {
        var actions = typeof(ProvidersController).GetMethods()
            .Where(method => method.Name == nameof(ProvidersController.CreateOrganization))
            .Concat(typeof(ToolsController).GetMethods()
                .Where(method => method.Name == nameof(ToolsController.GenerateLicense)))
            .ToList();

        Assert.NotEmpty(actions);
        Assert.All(actions, method =>
            Assert.False(method.IsDefined(typeof(RequirePaymentProcessorAttribute), inherit: true),
                $"{method.DeclaringType!.Name}.{method.Name} still uses [RequirePaymentProcessor]"));
        Assert.False(typeof(SalesAssistedTrialController).IsDefined(typeof(RequirePaymentProcessorAttribute), inherit: true));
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
