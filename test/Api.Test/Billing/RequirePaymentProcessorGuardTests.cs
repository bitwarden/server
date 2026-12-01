using Bit.Api.Billing.Controllers;
using Bit.Core.Billing.Filters;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Bit.Api.Test.Billing;

public class RequirePaymentProcessorGuardTests
{
    private const string BillingControllersNamespace = "Bit.Api.Billing.Controllers";

    public static TheoryData<Type> GuardedBillingControllers()
    {
        var controllers = typeof(PlansController).Assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false }
                           && typeof(ControllerBase).IsAssignableFrom(type)
                           && IsInBillingControllersNamespace(type)
                           && type != typeof(PlansController));

        return new TheoryData<Type>(controllers);
    }

    [Fact]
    public void BillingControllers_DiscoveryFindsControllers()
    {
        Assert.NotEmpty(GuardedBillingControllers());
    }

    [Theory]
    [MemberData(nameof(GuardedBillingControllers))]
    public void BillingController_RequiresPaymentProcessor(Type controller)
    {
        Assert.True(controller.IsDefined(typeof(RequirePaymentProcessorAttribute), inherit: true),
            $"{controller.Name} is missing [RequirePaymentProcessor]");
    }

    [Fact]
    public void PlansController_IsNotGuarded()
    {
        Assert.False(typeof(PlansController).IsDefined(typeof(RequirePaymentProcessorAttribute), inherit: true));
    }

    private static bool IsInBillingControllersNamespace(Type type) =>
        type.Namespace == BillingControllersNamespace
        || (type.Namespace?.StartsWith(BillingControllersNamespace + ".") ?? false);
}
