using Bit.Core.Auth.Identity;
using Bit.Core.Enums;
using Bit.Core.Services;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.TrustPolicies;
using Bit.Identity.IdentityServer.RequestValidators.TokenExchange;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Xunit;

namespace Bit.Identity.Test.IdentityServer.RequestValidators.TokenExchange;

public class WorkloadExchangeAuditorTests
{
    private static readonly Guid _serviceAccountId = Guid.NewGuid();
    private static readonly Guid _organizationId = Guid.NewGuid();

    private sealed class Fixture
    {
        public IEventService Events { get; } = Substitute.For<IEventService>();
        public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 1, 1, 0, 0, 10, TimeSpan.Zero));
        public ILogger<WorkloadExchangeAuditor> Logger { get; } = Substitute.For<ILogger<WorkloadExchangeAuditor>>();
        public IDistributedCache Cache { get; set; } =
            new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));

        public ITokenExchangeCounterStore Store { get; set; } =
            new MemoryTokenExchangeCounterStore(new MemoryCache(new MemoryCacheOptions()));

        public WorkloadExchangeAuditor Build() => new(Events, Cache, Store, Time, Logger);

        public int EventCount(EventType type) => Events.ReceivedCalls().Count(c =>
            c.GetMethodInfo().Name == nameof(IEventService.LogServiceAccountEventAsync)
            && (EventType)c.GetArguments()[2]! == type);
    }

    [Fact]
    public void ThousandBadSignatures_WriteNoEvents()
    {
        var f = new Fixture();
        var sut = f.Build();

        for (var i = 0; i < 1000; i++)
        {
            sut.RecordUnverifiedFailure(WorkloadExchangeUnverifiedFailure.SignatureInvalid);
        }

        Assert.Empty(f.Events.ReceivedCalls());
    }

    [Fact]
    public async Task EveryVerifiedExchange_IsCountedInMetric_EvenWithinOneWindow()
    {
        var f = new Fixture();
        var sut = f.Build();
        var total = 0L;
        using var listener = new System.Diagnostics.Metrics.MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == "Bit.Identity.WorkloadExchange" && instrument.Name == "workload_exchange.verified")
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, value, _, _) => Interlocked.Add(ref total, value));
        listener.Start();

        for (var i = 0; i < 5; i++)
        {
            await sut.RecordVerifiedAsync(_serviceAccountId, _organizationId, Guid.NewGuid(),
                WorkloadExchangeOutcome.Succeeded);
        }

        Assert.Equal(5, Interlocked.Read(ref total));
    }

    [Fact]
    public async Task ManyExchangesInOneWindow_WriteOneEvent_AndNextWindowLogsCount()
    {
        var f = new Fixture();
        var sut = f.Build();
        var policy = Guid.NewGuid();

        for (var i = 0; i < 7; i++)
        {
            await sut.RecordVerifiedAsync(_serviceAccountId, _organizationId, policy, WorkloadExchangeOutcome.Succeeded);
        }

        Assert.Equal(1, f.EventCount(EventType.ServiceAccount_WorkloadExchange_Succeeded));
        await f.Events.Received(1).LogServiceAccountEventAsync(_serviceAccountId,
            Arg.Is<List<ServiceAccount>>(l => l.Count == 1 && l[0].Id == _serviceAccountId
                && l[0].OrganizationId == _organizationId),
            EventType.ServiceAccount_WorkloadExchange_Succeeded, IdentityClientType.ServiceAccount,
            Arg.Any<DateTime?>());

        f.Time.Advance(WorkloadExchangeAuditor.Window);
        await sut.RecordVerifiedAsync(_serviceAccountId, _organizationId, policy, WorkloadExchangeOutcome.Succeeded);

        Assert.Equal(2, f.EventCount(EventType.ServiceAccount_WorkloadExchange_Succeeded));
        Assert.Contains(f.Logger.ReceivedCalls(), c => c.GetArguments().Length > 2
            && c.GetArguments()[2]!.ToString()!.Contains("window closed")
            && c.GetArguments()[2]!.ToString()!.Contains("Count: 7"));
    }

    [Fact]
    public async Task DifferentOutcomesAndPolicies_AreAggregatedSeparately()
    {
        var f = new Fixture();
        var sut = f.Build();

        await sut.RecordVerifiedAsync(_serviceAccountId, _organizationId, Guid.NewGuid(), WorkloadExchangeOutcome.Succeeded);
        await sut.RecordVerifiedAsync(_serviceAccountId, _organizationId, Guid.NewGuid(), WorkloadExchangeOutcome.Succeeded);
        await sut.RecordVerifiedAsync(_serviceAccountId, _organizationId, null, WorkloadExchangeOutcome.NoMatchingPolicy);
        await sut.RecordVerifiedAsync(_serviceAccountId, _organizationId, null, WorkloadExchangeOutcome.NoMatchingPolicy);

        Assert.Equal(2, f.EventCount(EventType.ServiceAccount_WorkloadExchange_Succeeded));
        Assert.Equal(1, f.EventCount(EventType.ServiceAccount_WorkloadExchange_Failed_NoMatchingPolicy));
    }

    [Fact]
    public async Task ConcurrentFirstRequests_WriteExactlyOneEvent()
    {
        var f = new Fixture();
        var sut = f.Build();
        var policy = Guid.NewGuid();

        await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => Task.Run(() =>
            sut.RecordVerifiedAsync(_serviceAccountId, _organizationId, policy, WorkloadExchangeOutcome.Succeeded))));

        Assert.Equal(1, f.EventCount(EventType.ServiceAccount_WorkloadExchange_Succeeded));
    }

    [Fact]
    public async Task ConcurrentFirstRequests_WithSlowCache_StillWriteExactlyOneEvent()
    {
        var f = new Fixture { Cache = new SlowCache() };
        var sut = f.Build();

        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() =>
            sut.RecordVerifiedAsync(_serviceAccountId, _organizationId, null, WorkloadExchangeOutcome.NoMatchingPolicy))));

        Assert.Equal(1, f.EventCount(EventType.ServiceAccount_WorkloadExchange_Failed_NoMatchingPolicy));
    }

    private sealed class SlowCache : IDistributedCache
    {
        private readonly MemoryDistributedCache _inner =
            new(Options.Create(new MemoryDistributedCacheOptions()));

        public byte[]? Get(string key) => _inner.Get(key);
        public async Task<byte[]?> GetAsync(string key, CancellationToken token = default)
        {
            await Task.Delay(20, token);
            return await _inner.GetAsync(key, token);
        }
        public void Refresh(string key) => _inner.Refresh(key);
        public Task RefreshAsync(string key, CancellationToken token = default) => _inner.RefreshAsync(key, token);
        public void Remove(string key) => _inner.Remove(key);
        public Task RemoveAsync(string key, CancellationToken token = default) => _inner.RemoveAsync(key, token);
        public void Set(string key, byte[] value, DistributedCacheEntryOptions options) => _inner.Set(key, value, options);
        public Task SetAsync(string key, byte[] value, DistributedCacheEntryOptions options,
            CancellationToken token = default) => _inner.SetAsync(key, value, options, token);
    }

    [Theory]
    [InlineData(WorkloadExchangeOutcome.InvalidToken, EventType.ServiceAccount_WorkloadExchange_Failed_InvalidToken)]
    [InlineData(WorkloadExchangeOutcome.PolicyDenied, EventType.ServiceAccount_WorkloadExchange_Failed_PolicyDenied)]
    [InlineData(WorkloadExchangeOutcome.RateLimited, EventType.ServiceAccount_WorkloadExchange_Failed_PolicyDenied)]
    public async Task FailureOutcomes_MapToTheirEventType(WorkloadExchangeOutcome outcome, EventType expected)
    {
        var f = new Fixture();
        var sut = f.Build();

        await sut.RecordVerifiedAsync(_serviceAccountId, _organizationId, null, outcome);

        Assert.Equal(1, f.EventCount(expected));
    }

    [Fact]
    public async Task RateLimitedAndPolicyDenied_AreAggregatedSeparately_AndNeverUseReservedTypes()
    {
        var f = new Fixture();
        var sut = f.Build();

        await sut.RecordVerifiedAsync(_serviceAccountId, _organizationId, null, WorkloadExchangeOutcome.RateLimited);
        await sut.RecordVerifiedAsync(_serviceAccountId, _organizationId, null, WorkloadExchangeOutcome.RateLimited);
        await sut.RecordVerifiedAsync(_serviceAccountId, _organizationId, null, WorkloadExchangeOutcome.PolicyDenied);

        Assert.Equal(2, f.EventCount(EventType.ServiceAccount_WorkloadExchange_Failed_PolicyDenied));
        Assert.DoesNotContain(f.Events.ReceivedCalls(), c =>
            (int)(EventType)c.GetArguments()[2]! is 2306 or 2307);
    }

    [Fact]
    public async Task CounterStoreThrows_DoesNotThrow_AndWritesNoEvent()
    {
        var f = new Fixture { Store = Substitute.For<ITokenExchangeCounterStore>() };
        f.Store.IncrementAsync(default!, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("down"));
        var sut = f.Build();

        var ex = await Record.ExceptionAsync(() =>
            sut.RecordVerifiedAsync(_serviceAccountId, _organizationId, null, WorkloadExchangeOutcome.RateLimited));

        Assert.Null(ex);
        Assert.Empty(f.Events.ReceivedCalls());
    }

    [Fact]
    public async Task EventStoreThrows_DoesNotThrow()
    {
        var f = new Fixture();
        f.Events.LogServiceAccountEventAsync(default, default!, default, default, default)
            .ThrowsAsyncForAnyArgs(new InvalidOperationException("event store down"));
        var sut = f.Build();

        var ex = await Record.ExceptionAsync(() =>
            sut.RecordVerifiedAsync(_serviceAccountId, _organizationId, Guid.NewGuid(), WorkloadExchangeOutcome.Succeeded));

        Assert.Null(ex);
    }

    [Fact]
    public async Task CacheThrows_DoesNotThrow_AndWritesNoEvent()
    {
        var f = new Fixture { Cache = Substitute.For<IDistributedCache>() };
        _ = f.Cache.GetAsync(default!, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("cache down"));
        var sut = f.Build();

        var ex = await Record.ExceptionAsync(() =>
            sut.RecordVerifiedAsync(_serviceAccountId, _organizationId, Guid.NewGuid(), WorkloadExchangeOutcome.Succeeded));

        Assert.Null(ex);
        Assert.Equal(0, f.EventCount(EventType.ServiceAccount_WorkloadExchange_Succeeded));
    }
}
