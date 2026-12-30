using Bit.Core.Billing.Filters;
using Bit.Core.Billing.Settings;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace Bit.Admin.Billing.Filters;

/// <summary>
/// Portal counterpart of <see cref="RequirePaymentProcessorAttribute"/>. When the deployment has no payment
/// processor (<see cref="BillingCapabilitySettings.HasPaymentProcessor"/> is <see langword="false"/>), sends
/// staff to Portal home with an error toast instead of running the action.
/// </summary>
/// <remarks>
/// Sets the result rather than throwing: the Portal's <c>/error</c> handler redirects back to the failing page,
/// so a thrown refusal on a page's own action would redirect forever.
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false)]
public sealed class RequirePaymentProcessorPortalAttribute : Attribute, IActionFilter
{
    public void OnActionExecuting(ActionExecutingContext context)
    {
        var settings = context.HttpContext.RequestServices
            .GetRequiredService<IOptions<BillingCapabilitySettings>>().Value;
        if (settings.HasPaymentProcessor)
        {
            return;
        }

        if (context.Controller is Controller controller)
        {
            controller.TempData["Error"] = RequirePaymentProcessorAttribute.ErrorMessage;
        }

        context.Result = new RedirectToActionResult("Index", "Home", null);
    }

    public void OnActionExecuted(ActionExecutedContext context) { }
}
