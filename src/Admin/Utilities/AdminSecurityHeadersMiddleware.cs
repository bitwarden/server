using System.Security.Cryptography;
using Bit.Core.Settings;
using Microsoft.Extensions.Primitives;

namespace Bit.Admin.Utilities;

public sealed class AdminSecurityHeadersMiddleware
{
    public const string CspNonceItemKey = "Admin.CspNonce";

    private readonly RequestDelegate _next;
    private readonly bool _sendHsts;
    private readonly bool _sendReferrerPolicy;

    public AdminSecurityHeadersMiddleware(
        RequestDelegate next,
        IWebHostEnvironment environment,
        GlobalSettings globalSettings)
    {
        _next = next;
        // Self-hosted nginx already sends HSTS and Referrer-Policy for /admin.
        _sendHsts = !environment.IsDevelopment() && !globalSettings.SelfHosted;
        _sendReferrerPolicy = !globalSettings.SelfHosted;
    }

    public Task Invoke(HttpContext context)
    {
        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        context.Items[CspNonceItemKey] = nonce;

        // https://developer.mozilla.org/en-US/docs/Web/HTTP/Headers/Strict-Transport-Security
        if (_sendHsts)
        {
            context.Response.Headers.Append("strict-transport-security", new StringValues("max-age=31536000; includeSubDomains"));
        }

        // https://developer.mozilla.org/en-US/docs/Web/HTTP/Headers/Content-Security-Policy-Report-Only
        context.Response.Headers.Append("content-security-policy-report-only",
            new StringValues($"default-src 'self'; script-src 'self' 'nonce-{nonce}'; img-src 'self' data:"));

        // https://developer.mozilla.org/en-US/docs/Web/HTTP/Headers/Cross-Origin-Opener-Policy
        context.Response.Headers.Append("cross-origin-opener-policy", new StringValues("same-origin"));

        // https://developer.mozilla.org/en-US/docs/Web/HTTP/Headers/Cross-Origin-Embedder-Policy
        context.Response.Headers.Append("cross-origin-embedder-policy", new StringValues("require-corp"));

        // https://developer.mozilla.org/en-US/docs/Web/HTTP/Headers/Referrer-Policy
        if (_sendReferrerPolicy)
        {
            context.Response.Headers.Append("referrer-policy", new StringValues("strict-origin-when-cross-origin"));
        }

        // https://developer.mozilla.org/en-US/docs/Web/HTTP/Headers/Permissions-Policy
        context.Response.Headers.Append("permissions-policy", new StringValues("camera=(), microphone=(), geolocation=()"));

        return _next(context);
    }
}
