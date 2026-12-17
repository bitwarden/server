using Bit.Core.Billing.Settings;
using Bit.Core.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Bit.Core.Billing.Filters;

/// <summary>
/// The minimal-API counterpart of <see cref="RequirePaymentProcessorAttribute"/>: refuses the request by throwing a
/// <see cref="BadRequestException"/> when the deployment has no payment processor.
/// </summary>
/// <remarks>
/// Each subscription library attaches this to its own endpoint group, after <c>WithBasicExceptionHandling()</c>,
/// which maps the exception to the 400 <c>ErrorResponseModel</c>.
/// </remarks>
public sealed class RequirePaymentProcessorEndpointFilter(IOptions<BillingCapabilitySettings> settings) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        if (!settings.Value.HasPaymentProcessor)
        {
            throw new BadRequestException(RequirePaymentProcessorAttribute.ErrorMessage);
        }

        return await next(context);
    }
}
