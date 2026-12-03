using Microsoft.Extensions.Primitives;

namespace Bit.Admin.Utilities;

public sealed class AdminSecurityHeadersMiddleware
{
    private readonly RequestDelegate _next;
    private readonly bool _sendHsts;

    public AdminSecurityHeadersMiddleware(
        RequestDelegate next,
        IWebHostEnvironment environment)
    {
        _next = next;
        _sendHsts = !environment.IsDevelopment();
    }

    public Task Invoke(HttpContext context)
    {
        // https://developer.mozilla.org/en-US/docs/Web/HTTP/Headers/Strict-Transport-Security
        if (_sendHsts)
        {
            context.Response.Headers.Append("strict-transport-security", new StringValues("max-age=31536000; includeSubDomains"));
        }

        // https://developer.mozilla.org/en-US/docs/Web/HTTP/Headers/Cross-Origin-Opener-Policy
        context.Response.Headers.Append("cross-origin-opener-policy", new StringValues("same-origin"));

        // https://developer.mozilla.org/en-US/docs/Web/HTTP/Headers/Cross-Origin-Embedder-Policy
        context.Response.Headers.Append("cross-origin-embedder-policy", new StringValues("require-corp"));

        // https://developer.mozilla.org/en-US/docs/Web/HTTP/Headers/Referrer-Policy
        context.Response.Headers.Append("referrer-policy", new StringValues("strict-origin-when-cross-origin"));

        // https://developer.mozilla.org/en-US/docs/Web/HTTP/Headers/Permissions-Policy
        context.Response.Headers.Append("permissions-policy", new StringValues("camera=(), microphone=(), geolocation=()"));

        return _next(context);
    }
}
