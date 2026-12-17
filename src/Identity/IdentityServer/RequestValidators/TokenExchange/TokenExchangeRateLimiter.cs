using System.Diagnostics.Metrics;
using Bit.Core.Settings;

namespace Bit.Identity.IdentityServer.RequestValidators.TokenExchange;

/// <summary>
/// Fixed-window limit per service account, applied only after the external token's signature has verified. There is
/// deliberately no pre-verification bucket per key id: an unauthenticated caller could use it to lock out a real key.
/// <para>
/// Fail-open: when the counter store throws (for example Redis is down), the request is allowed, a warning is logged
/// and <see cref="StoreFailureMetricName"/> is incremented. This trades the per-account limit for availability during
/// an outage; the per-IP limits on the endpoint still apply. Alert on the metric.
/// </para>
/// </summary>
public sealed class TokenExchangeRateLimiter(
    ITokenExchangeCounterStore store,
    GlobalSettings globalSettings,
    TimeProvider timeProvider,
    ILogger<TokenExchangeRateLimiter> logger) : ITokenExchangeRateLimiter
{
    public const string MeterName = "Bit.Identity.TokenExchange";
    public const string StoreFailureMetricName = "bitwarden.identity.token_exchange.rate_limit_store_failures";

    private static readonly Meter _meter = new(MeterName);
    private static readonly Counter<long> _storeFailures = _meter.CreateCounter<long>(StoreFailureMetricName,
        description: "Token exchange rate limit checks allowed because the counter store failed.");

    public async Task<TokenExchangeRateLimitResult> TryAcquireAsync(Guid serviceAccountId)
    {
        var settings = globalSettings.SecretsManagerOidc;
        var windowMilliseconds = settings.ServiceAccountRateLimitWindowSeconds * 1000L;
        if (windowMilliseconds <= 0 || settings.ServiceAccountRateLimitRequests <= 0)
        {
            logger.LogWarning("Token exchange per service account rate limit is not configured; allowing the request.");
            return TokenExchangeRateLimitResult.Permit;
        }

        var now = timeProvider.GetUtcNow().ToUnixTimeMilliseconds();
        var windowIndex = now / windowMilliseconds;
        var millisecondsUntilReset = (windowIndex + 1) * windowMilliseconds - now;

        try
        {
            var count = await store.IncrementAsync($"sm-token-exchange:{serviceAccountId:N}:{windowIndex}",
                TimeSpan.FromMilliseconds(millisecondsUntilReset));
            return count <= settings.ServiceAccountRateLimitRequests
                ? TokenExchangeRateLimitResult.Permit
                : new TokenExchangeRateLimitResult(false, Math.Max(1, (int)Math.Ceiling(millisecondsUntilReset / 1000d)));
        }
        catch (Exception exception)
        {
            _storeFailures.Add(1);
            logger.LogWarning("Token exchange rate limit store failed with {ExceptionType}; allowing the request.",
                exception.GetType().FullName);
            return TokenExchangeRateLimitResult.Permit;
        }
    }
}
