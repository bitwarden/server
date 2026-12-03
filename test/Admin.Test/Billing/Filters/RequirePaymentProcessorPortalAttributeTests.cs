using Bit.Admin.Billing.Filters;
using Bit.Core.Billing.Filters;
using Bit.Core.Billing.Settings;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Admin.Test.Billing.Filters;

public class RequirePaymentProcessorPortalAttributeTests
{
    [Fact]
    public void OnActionExecuting_NoPaymentProcessor_RedirectsHomeWithError()
    {
        var (ctx, controller) = BuildControllerContext(new BillingCapabilitySettings { HasPaymentProcessor = false });

        new RequirePaymentProcessorPortalAttribute().OnActionExecuting(ctx);

        var redirect = Assert.IsType<RedirectToActionResult>(ctx.Result);
        Assert.Equal("Index", redirect.ActionName);
        Assert.Equal("Home", redirect.ControllerName);
        Assert.Equal(RequirePaymentProcessorAttribute.ErrorMessage, controller.TempData["Error"]);
    }

    [Fact]
    public void OnActionExecuting_NoPaymentProcessor_NonControllerStillRedirects()
    {
        var ctx = BuildContext(new BillingCapabilitySettings { HasPaymentProcessor = false }, controller: new object());

        new RequirePaymentProcessorPortalAttribute().OnActionExecuting(ctx);

        Assert.IsType<RedirectToActionResult>(ctx.Result);
    }

    [Fact]
    public void OnActionExecuting_HasPaymentProcessor_DoesNotShortCircuit()
    {
        var (ctx, controller) = BuildControllerContext(new BillingCapabilitySettings { HasPaymentProcessor = true });

        new RequirePaymentProcessorPortalAttribute().OnActionExecuting(ctx);

        Assert.Null(ctx.Result);
        Assert.Null(controller.TempData["Error"]);
    }

    [Fact]
    public void OnActionExecuting_DefaultSettings_DoesNotShortCircuit()
    {
        var (ctx, _) = BuildControllerContext(new BillingCapabilitySettings());

        new RequirePaymentProcessorPortalAttribute().OnActionExecuting(ctx);

        Assert.Null(ctx.Result);
    }

    private static (ActionExecutingContext Context, Controller Controller) BuildControllerContext(
        BillingCapabilitySettings settings)
    {
        var controller = Substitute.For<Controller>();
        var ctx = BuildContext(settings, controller);
        controller.TempData = new TempDataDictionary(ctx.HttpContext, Substitute.For<ITempDataProvider>());
        return (ctx, controller);
    }

    private static ActionExecutingContext BuildContext(BillingCapabilitySettings settings, object controller)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IOptions<BillingCapabilitySettings>>(Options.Create(settings));
        var httpContext = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };

        var actionContext = new ActionContext(httpContext, new RouteData(), new ControllerActionDescriptor());
        return new ActionExecutingContext(actionContext, [], new Dictionary<string, object>(), controller);
    }
}
