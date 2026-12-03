using Bit.Core.Billing.Settings;
using Bit.Core.Exceptions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Bit.Core.Billing.Filters;

/// <summary>
/// Refuses the request when the deployment has no payment processor
/// (<see cref="BillingCapabilitySettings.HasPaymentProcessor"/> is <see langword="false"/>) by throwing a
/// <see cref="BadRequestException"/>, which hosts that map it (Api, Identity) turn into a 400.
/// </summary>
/// <remarks>
/// Don't use this in the Bitwarden Portal: its <c>/error</c> handler redirects back to the failing page, so a
/// thrown refusal loops. Use the Portal's <c>RequirePaymentProcessorPortalAttribute</c> there.
/// </remarks>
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
