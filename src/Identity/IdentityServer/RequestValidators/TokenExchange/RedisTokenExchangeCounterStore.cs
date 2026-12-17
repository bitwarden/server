using StackExchange.Redis;

namespace Bit.Identity.IdentityServer.RequestValidators.TokenExchange;

/// <summary>
/// Keeps token exchange counters in the Redis instance used for distributed IP rate limiting.
/// </summary>
public sealed class RedisTokenExchangeCounterStore(IConnectionMultiplexer connectionMultiplexer)
    : ITokenExchangeCounterStore
{
    // A script so the increment and the expiry are atomic and a counter can't be left without an expiry.
    private const string IncrementScript = """
        local count = redis.call('INCR', KEYS[1])
        if count == 1 then
            redis.call('PEXPIRE', KEYS[1], ARGV[1])
        end
        return count
        """;

    public async Task<long> IncrementAsync(string key, TimeSpan expiry)
    {
        // Fail fast rather than queue the command until it times out.
        if (!connectionMultiplexer.IsConnected)
        {
            throw new RedisConnectionException(ConnectionFailureType.UnableToConnect, "Redis is not connected.");
        }

        var result = await connectionMultiplexer.GetDatabase().ScriptEvaluateAsync(IncrementScript,
            [(RedisKey)key], [(RedisValue)(long)expiry.TotalMilliseconds]);
        return (long)result;
    }
}
