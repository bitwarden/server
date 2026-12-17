using Bit.Core.Settings;
using Bit.Identity.IdentityServer.RequestValidators.TokenExchange;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Bit.Identity.Test.IdentityServer.RequestValidators.TokenExchange;

public class TokenExchangeRateLimiterTests
{
    private static GlobalSettings Settings(int requests = 2, int windowSeconds = 60) => new()
    {
        SecretsManagerOidc = { ServiceAccountRateLimitRequests = requests, ServiceAccountRateLimitWindowSeconds = windowSeconds },
    };

    private static TokenExchangeRateLimiter Build(ITokenExchangeCounterStore store, FakeTimeProvider time,
        GlobalSettings? settings = null) =>
        new(store, settings ?? Settings(), time, Substitute.For<ILogger<TokenExchangeRateLimiter>>());

    [Fact]
    public async Task LimitHit_AfterConfiguredRequestsWithinWindow()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 10, TimeSpan.Zero));
        var sut = Build(new DictionaryStore(), time);
        var serviceAccountId = Guid.NewGuid();

        Assert.True((await sut.TryAcquireAsync(serviceAccountId)).Allowed);
        Assert.True((await sut.TryAcquireAsync(serviceAccountId)).Allowed);
        Assert.False((await sut.TryAcquireAsync(serviceAccountId)).Allowed);
        // Other service accounts have their own bucket.
        Assert.True((await sut.TryAcquireAsync(Guid.NewGuid())).Allowed);
    }

    [Fact]
    public async Task NewWindow_ResetsCounter()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 10, TimeSpan.Zero));
        var sut = Build(new DictionaryStore(), time, Settings(requests: 1));
        var serviceAccountId = Guid.NewGuid();

        Assert.True((await sut.TryAcquireAsync(serviceAccountId)).Allowed);
        Assert.False((await sut.TryAcquireAsync(serviceAccountId)).Allowed);
        time.Advance(TimeSpan.FromSeconds(61));
        Assert.True((await sut.TryAcquireAsync(serviceAccountId)).Allowed);
    }

    [Fact]
    public async Task LimitHit_ReportsSecondsLeftInWindow()
    {
        // 10 seconds into a 60 second window: 50 seconds left.
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 10, TimeSpan.Zero));
        var sut = Build(new DictionaryStore(), time, Settings(requests: 1));
        var serviceAccountId = Guid.NewGuid();

        await sut.TryAcquireAsync(serviceAccountId);
        var limited = await sut.TryAcquireAsync(serviceAccountId);

        Assert.False(limited.Allowed);
        Assert.Equal(50, limited.RetryAfterSeconds);
    }

    [Fact]
    public async Task LimitHit_NearWindowEnd_ReportsAtLeastOneSecond()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 59, 999, TimeSpan.Zero));
        var sut = Build(new DictionaryStore(), time, Settings(requests: 1));
        var serviceAccountId = Guid.NewGuid();

        await sut.TryAcquireAsync(serviceAccountId);

        Assert.Equal(1, (await sut.TryAcquireAsync(serviceAccountId)).RetryAfterSeconds);
    }

    [Fact]
    public async Task StoreDown_FailsOpen_LogsWarningAndIncrementsMetric()
    {
        var store = Substitute.For<ITokenExchangeCounterStore>();
        store.IncrementAsync(Arg.Any<string>(), Arg.Any<TimeSpan>()).ThrowsAsync(new InvalidOperationException("redis down"));
        var logger = Substitute.For<ILogger<TokenExchangeRateLimiter>>();
        var sut = new TokenExchangeRateLimiter(store, Settings(), new FakeTimeProvider(), logger);
        long measured = 0;
        using var listener = new System.Diagnostics.Metrics.MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == TokenExchangeRateLimiter.MeterName
                && instrument.Name == TokenExchangeRateLimiter.StoreFailureMetricName)
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, value, _, _) => Interlocked.Add(ref measured, value));
        listener.Start();

        Assert.True((await sut.TryAcquireAsync(Guid.NewGuid())).Allowed);

        Assert.Equal(1, Interlocked.Read(ref measured));
        Assert.Single(logger.ReceivedCalls(), c => c.GetMethodInfo().Name == "Log"
            && (LogLevel)c.GetArguments()[0]! == LogLevel.Warning);
    }

    private sealed class DictionaryStore : ITokenExchangeCounterStore
    {
        private readonly Dictionary<string, long> _counts = [];

        public Task<long> IncrementAsync(string key, TimeSpan expiry)
        {
            _counts[key] = _counts.GetValueOrDefault(key) + 1;
            return Task.FromResult(_counts[key]);
        }
    }
}
