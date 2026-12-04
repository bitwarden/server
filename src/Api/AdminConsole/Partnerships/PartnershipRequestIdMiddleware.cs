namespace Bit.Api.AdminConsole.Partnerships;

/// <summary>
/// Adds the <see cref="PartnershipRequestId.HeaderName"/> header to every response on a partnership endpoint path, and
/// returns the partnership error envelope for a path under the prefix that matches no endpoint.
/// </summary>
public sealed class PartnershipRequestIdMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (!context.Request.Path.StartsWithSegments(PartnershipRoutes.Prefix, StringComparison.OrdinalIgnoreCase))
        {
            await next(context);
            return;
        }

        context.Response.Headers[PartnershipRequestId.HeaderName] = PartnershipRequestId.Get(context);
        await next(context);

        if (context.GetEndpoint() is null &&
            context.Response.StatusCode == StatusCodes.Status404NotFound &&
            !context.Response.HasStarted)
        {
            await context.Response.WriteAsJsonAsync(PartnershipErrorResults.UnmatchedPath(context));
        }
    }
}
