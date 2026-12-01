using Bit.Core.Billing.Settings;
using Bit.Core.Models.Api;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Bit.Core.Billing.Filters;

/// <summary>
/// The minimal-API counterpart of <see cref="RequirePaymentProcessorAttribute"/>: refuses the request with a 400
/// <see cref="ErrorResponseModel"/> when the deployment has no payment processor.
/// </summary>
/// <remarks>
/// Returns the 400 rather than throwing, because it is added to an outer route group and runs before the inner
/// group's exception handling, which would otherwise never see the exception.
/// </remarks>
public sealed class RequirePaymentProcessorEndpointFilter(IOptions<BillingCapabilitySettings> settings) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        if (!settings.Value.HasPaymentProcessor)
        {
            return Results.Json(
                new ErrorResponseModel(RequirePaymentProcessorAttribute.ErrorMessage),
                statusCode: StatusCodes.Status400BadRequest);
        }

        return await next(context);
    }
}
