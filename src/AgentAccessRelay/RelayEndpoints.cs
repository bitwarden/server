using System.Security.Claims;
using Duende.IdentityModel;

namespace Bit.AgentAccessRelay;

internal static class RelayEndpoints
{
    private static readonly TimeSpan _keepAliveInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan _keepAliveTimeout = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Maps the two WebSocket endpoints. Both speak protocol v0; <c>/user</c> also needs a Bitwarden access token,
    /// in the <c>Authorization</c> header or the <c>access_token</c> query parameter.
    /// </summary>
    public static void MapRelayEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.Map("/user", context => AcceptAsync(context, RelayRole.User))
            .RequireAuthorization("Application");
        endpoints.Map("/remote", context => AcceptAsync(context, RelayRole.Remote))
            .AllowAnonymous();
    }

    private static async Task AcceptAsync(HttpContext context, RelayRole role)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        Guid? userId = null;
        if (role == RelayRole.User)
        {
            if (!Guid.TryParse(context.User.FindFirstValue(JwtClaimTypes.Subject), out var subject))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            userId = subject;
        }

        using var socket = await context.WebSockets.AcceptWebSocketAsync(new WebSocketAcceptContext
        {
            KeepAliveInterval = _keepAliveInterval,
            KeepAliveTimeout = _keepAliveTimeout,
        });

        await context.RequestServices.GetRequiredService<RelayConnectionHandler>()
            .RunAsync(socket, role, userId, context.RequestAborted);
    }
}
