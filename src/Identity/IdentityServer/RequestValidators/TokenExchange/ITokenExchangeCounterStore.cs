namespace Bit.Identity.IdentityServer.RequestValidators.TokenExchange;

/// <summary>
/// Fixed-window counters shared across Identity instances when a distributed store is configured.
/// </summary>
public interface ITokenExchangeCounterStore
{
    /// <summary>
    /// Increments the counter for <paramref name="key"/> and returns its new value. A new counter expires after
    /// <paramref name="expiry"/>. Throws when the store is unavailable.
    /// </summary>
    Task<long> IncrementAsync(string key, TimeSpan expiry);
}
