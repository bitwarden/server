using Bit.Admin.Auth.Controllers;
using Bit.Admin.Controllers;
using Bit.Admin.Providers.Controllers;
using Bit.Core.Billing.Filters;
using Xunit;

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
        Assert.True(typeof(SalesAssistedTrialController).IsDefined(typeof(RequirePaymentProcessorAttribute), inherit: true));
    }

    private static void AssertActionGuarded(Type controller, string actionName)
    {
        var methods = controller.GetMethods().Where(method => method.Name == actionName).ToList();
        Assert.NotEmpty(methods);
        Assert.All(methods, method =>
            Assert.True(method.IsDefined(typeof(RequirePaymentProcessorAttribute), inherit: true),
                $"{controller.Name}.{actionName} is missing [RequirePaymentProcessor]"));
    }
}
