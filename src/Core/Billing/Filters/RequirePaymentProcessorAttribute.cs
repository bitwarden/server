using Bit.Core.Billing.Settings;
using Bit.Core.Exceptions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Bit.Core.Billing.Filters;

/// <summary>
/// Refuses the request with a 400 when the deployment has no payment processor
/// (<see cref="BillingCapabilitySettings.HasPaymentProcessor"/> is <see langword="false"/>).
/// </summary>
public class RequirePaymentProcessorAttribute : ActionFilterAttribute
{
    public const string ErrorMessage = "Not available without a payment processor.";

    public override void OnActionExecuting(ActionExecutingContext context)
    {
        var settings = context.HttpContext.RequestServices.GetRequiredService<IOptions<BillingCapabilitySettings>>();
        if (!settings.Value.HasPaymentProcessor)
        {
            throw new BadRequestException(ErrorMessage);
        }
    }
}
