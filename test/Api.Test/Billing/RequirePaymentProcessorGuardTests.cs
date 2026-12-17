using Bit.Api.Billing.Controllers;
using Bit.Api.Billing.Controllers.VNext;
using Bit.Api.Providers.Controllers;
using Bit.Core.Billing.Filters;
using Microsoft.AspNetCore.Mvc;
using Xunit;
using AdminConsoleOrganizationsController = Bit.Api.AdminConsole.Controllers.OrganizationsController;
using PublicOrganizationController = Bit.Api.Billing.Public.Controllers.OrganizationController;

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
                           && type != typeof(PlansController)
                           && type != typeof(OrganizationMetadataController));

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

    [Fact]
    public void OrganizationMetadataController_IsNotGuarded()
    {
        Assert.False(typeof(OrganizationMetadataController).IsDefined(typeof(RequirePaymentProcessorAttribute), inherit: true));
        Assert.False(typeof(BaseBillingController).IsAssignableFrom(typeof(OrganizationMetadataController)));
    }

    [Fact]
    public void OrganizationSignup_IsGuarded()
    {
        AssertActionGuarded(typeof(AdminConsoleOrganizationsController), nameof(AdminConsoleOrganizationsController.Post));
    }

    [Fact]
    public void OrganizationCreateWithoutPayment_IsGuarded()
    {
        AssertActionGuarded(typeof(AdminConsoleOrganizationsController),
            nameof(AdminConsoleOrganizationsController.CreateWithoutPaymentAsync));
    }

    [Fact]
    public void OrganizationStoragePurchase_IsGuarded()
    {
        AssertActionGuarded(typeof(AdminConsoleOrganizationsController),
            nameof(AdminConsoleOrganizationsController.PostStorage));
    }

    [Fact]
    public void ProviderClientsController_IsGuarded()
    {
        Assert.True(typeof(ProviderClientsController).IsDefined(typeof(RequirePaymentProcessorAttribute), inherit: true));
    }

    [Fact]
    public void ProviderOrganizationsController_IsGuarded()
    {
        Assert.True(typeof(ProviderOrganizationsController).IsDefined(typeof(RequirePaymentProcessorAttribute), inherit: true));
    }

    [Fact]
    public void PublicApiSubscriptionUpdate_IsGuarded()
    {
        AssertActionGuarded(typeof(PublicOrganizationController), nameof(PublicOrganizationController.PostSubscriptionAsync));
    }

    [Fact]
    public void PublicApiSubscriptionRead_IsNotGuarded()
    {
        var method = typeof(PublicOrganizationController).GetMethod(nameof(PublicOrganizationController.GetSubscriptionAsync));

        Assert.False(method!.IsDefined(typeof(RequirePaymentProcessorAttribute), inherit: true));
        Assert.False(typeof(PublicOrganizationController).IsDefined(typeof(RequirePaymentProcessorAttribute), inherit: true));
    }

    private static void AssertActionGuarded(Type controller, string actionName)
    {
        var methods = controller.GetMethods().Where(method => method.Name == actionName).ToList();
        Assert.NotEmpty(methods);
        Assert.All(methods, method =>
            Assert.True(method.IsDefined(typeof(RequirePaymentProcessorAttribute), inherit: true),
                $"{controller.Name}.{actionName} is missing [RequirePaymentProcessor]"));
    }

    private static bool IsInBillingControllersNamespace(Type type) =>
        type.Namespace == BillingControllersNamespace
        || (type.Namespace?.StartsWith(BillingControllersNamespace + ".") ?? false);
}
