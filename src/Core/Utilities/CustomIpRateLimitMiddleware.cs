using AspNetCoreRateLimit;
using Bit.Core.Models.Api;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Bit.Core.Utilities;

public class CustomIpRateLimitMiddleware : IpRateLimitMiddleware
{
    private readonly IpRateLimitOptions _options;

    public CustomIpRateLimitMiddleware(
        RequestDelegate next,
        IProcessingStrategy processingStrategy,
        IRateLimitConfiguration rateLimitConfiguration,
        IOptions<IpRateLimitOptions> options,
        IIpPolicyStore policyStore,
        ILogger<CustomIpRateLimitMiddleware> logger)
        : base(next, processingStrategy, options, policyStore, rateLimitConfiguration, logger)
    {
        _options = options.Value;
    }

    /// <summary>
    /// Rate-limit path for RFC 8693 token exchange requests. It does not match the generic
    /// <c>post:/connect/token</c> or any rule scoped to it, so the exchange gets its own IP rules and counters.
    /// </summary>
    public const string TokenExchangePath = "/connect/token#token-exchange";

    /// <summary>
    /// Grant type of the Secrets Manager token exchange. Must equal <c>CustomGrantTypes.TokenExchange</c> in Identity.
    /// </summary>
    public const string TokenExchangeGrantType = "urn:ietf:params:oauth:grant-type:token-exchange";

    private const string TokenPath = "/connect/token";

    public override async Task<ClientRequestIdentity> ResolveIdentityAsync(HttpContext httpContext)
    {
        var identity = await base.ResolveIdentityAsync(httpContext);

        if (await IsTokenExchangeRequestAsync(httpContext, identity))
        {
            identity.Path = TokenExchangePath;
        }

        return identity;
    }

    /// <summary>
    /// Reads <c>grant_type</c> with the same semantics as IdentityServer: blank values are dropped and duplicates
    /// are joined with a comma, so a request with two <c>grant_type</c> values is never treated as a token exchange.
    /// </summary>
    public static string? ReadGrantType(IEnumerable<string?> values)
    {
        var nonBlank = values.Where(v => !string.IsNullOrWhiteSpace(v)).ToArray();
        return nonBlank.Length == 0 ? null : string.Join(',', nonBlank);
    }

    private static async Task<bool> IsTokenExchangeRequestAsync(HttpContext httpContext, ClientRequestIdentity identity)
    {
        var request = httpContext.Request;
        if (!string.Equals(identity.HttpVerb, "post", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(identity.Path, TokenPath, StringComparison.OrdinalIgnoreCase)
            || !request.HasFormContentType)
        {
            return false;
        }

        try
        {
            // The form is cached on the request, so IdentityServer reads the same values afterwards.
            request.EnableBuffering();
            var form = await request.ReadFormAsync(httpContext.RequestAborted);
            var grantType = ReadGrantType(form["grant_type"].ToArray());
            return string.Equals(grantType, TokenExchangeGrantType, StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or BadHttpRequestException)
        {
            // An unreadable body keeps the generic limits.
            return false;
        }
    }

    public override Task ReturnQuotaExceededResponse(HttpContext httpContext, RateLimitRule rule, string retryAfter)
    {
        var message = string.IsNullOrWhiteSpace(_options.QuotaExceededMessage)
            ? $"Slow down! Too many requests. Try again in {rule.Period}."
            : _options.QuotaExceededMessage;
        httpContext.Response.Headers["Retry-After"] = retryAfter;
        httpContext.Response.StatusCode = _options.HttpStatusCode;
        var errorModel = new ErrorResponseModel { Message = message };
        return httpContext.Response.WriteAsJsonAsync(errorModel, httpContext.RequestAborted);
    }
}
