using Bit.Api.AdminConsole.Partnerships.Controllers;
using Bit.Api.AdminConsole.Partnerships.Idempotency;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Net.Http.Headers;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Bit.Api.AdminConsole.Partnerships;

/// <summary>
/// Documents the headers the partnership filters add at runtime: <see cref="PartnershipRequestId.HeaderName"/> on every
/// response, <c>Retry-After</c> on 429, and the idempotency headers on actions marked
/// <see cref="PartnershipIdempotentAttribute"/>.
/// </summary>
public sealed class PartnershipHeadersOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (context.ApiDescription.ActionDescriptor is not ControllerActionDescriptor action ||
            !typeof(PartnershipControllerBase).IsAssignableFrom(action.ControllerTypeInfo))
        {
            return;
        }

        var idempotent = action.EndpointMetadata.OfType<PartnershipIdempotentAttribute>().Any();
        if (idempotent)
        {
            operation.Parameters ??= [];
            operation.Parameters.Add(new OpenApiParameter
            {
                Name = PartnershipIdempotencyFilter.HeaderName,
                In = ParameterLocation.Header,
                Required = false,
                Description = "1 to 255 printable ASCII characters. Repeating the same request with the same key within "
                              + "24 hours returns the original response instead of running it again. The same key with a "
                              + "different request returns 409.",
                Schema = new OpenApiSchema
                {
                    Type = JsonSchemaType.String,
                    MinLength = 1,
                    MaxLength = PartnershipIdempotencyFilter.MaxKeyLength,
                },
            });
        }

        foreach (var (statusCode, response) in operation.Responses ?? [])
        {
            if (response is not OpenApiResponse concrete)
            {
                continue;
            }

            concrete.Headers ??= new Dictionary<string, IOpenApiHeader>();
            concrete.Headers[PartnershipRequestId.HeaderName] = StringHeader(
                "Identifies this request. Matches requestId in an error body; quote it when contacting support.");
            if (idempotent)
            {
                concrete.Headers[PartnershipIdempotencyFilter.ReplayedHeaderName] = StringHeader(
                    "\"true\" when this response replays an earlier request with the same Idempotency-Key.");
            }
            if (statusCode == "429")
            {
                concrete.Headers[HeaderNames.RetryAfter] = new OpenApiHeader
                {
                    Description = "Seconds until the partnership's rate limit window resets.",
                    Schema = new OpenApiSchema { Type = JsonSchemaType.Integer },
                };
            }
        }
    }

    private static OpenApiHeader StringHeader(string description) =>
        new() { Description = description, Schema = new OpenApiSchema { Type = JsonSchemaType.String } };
}
