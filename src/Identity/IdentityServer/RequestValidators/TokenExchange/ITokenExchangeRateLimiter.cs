namespace Bit.Identity.IdentityServer.RequestValidators.TokenExchange;

/// <summary>
/// Outcome of a per service account rate limit check.
/// </summary>
/// <param name="Allowed">False when the service account has exceeded its limit for the current window.</param>
/// <param name="RetryAfterSeconds">Whole seconds left in the current window (at least 1). Meaningful when not allowed.</param>
public readonly record struct TokenExchangeRateLimitResult(bool Allowed, int RetryAfterSeconds)
{
    public static TokenExchangeRateLimitResult Permit { get; } = new(true, 0);
}

/// <summary>
/// Per service account limit on token exchanges whose external token signature has been verified.
/// </summary>
public interface ITokenExchangeRateLimiter
{
    /// <summary>
    /// Counts one verified exchange for the service account. Not allowed when the limit is exceeded, with the
    /// seconds left in the window for a Retry-After header. Fails open: allowed when the counter store is
    /// unavailable (a warning is logged and a metric incremented), so a store outage never blocks exchanges.
    /// </summary>
    Task<TokenExchangeRateLimitResult> TryAcquireAsync(Guid serviceAccountId);
}
