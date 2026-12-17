using System.Diagnostics.Metrics;
using Bit.Core.Auth.Identity;
using Bit.Core.Enums;
using Bit.Core.Services;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.TrustPolicies;
using Microsoft.Extensions.Caching.Distributed;

namespace Bit.Identity.IdentityServer.RequestValidators.TokenExchange;

/// <summary>
/// Writes workload exchange events and structured logs.
/// <para>
/// Aggregation is flush-on-first-in-window-then-count. Time is cut into fixed 5 minute windows. The first
/// exchange for a (service account, trust policy, outcome) in a window writes the single event for that window.
/// Later ones in the same window only increment a counter in <see cref="IDistributedCache"/>. The event store has
/// no count or policy column (and none is added), so the event carries the service account and the outcome as its
/// type, while the trust policy id and the count go to structured Information logs: one line per window when it
/// opens and, when the next window opens, one line with the previous window's final count. A window that is
/// never followed by another exchange never logs its final count; the exact total per outcome is always available
/// from the <c>workload_exchange.verified</c> metric. Which request is first in a window is decided by an atomic
/// increment in <see cref="ITokenExchangeCounterStore"/> (shared across instances when Redis is configured), so
/// concurrent first requests write exactly one event. The count in the log lines is a best-effort cache counter
/// and approximate. If the store is unavailable nothing is written, so an outage can never turn into an
/// unaggregated event flood.
/// </para>
/// <para>
/// Nothing here throws, and nothing contains token claims, the key id or the token.
/// </para>
/// </summary>
public class WorkloadExchangeAuditor : IWorkloadExchangeAuditor
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);
    private const string KeyPrefix = "sm-wx-audit";
    private const string NoPolicy = "none";

    private static readonly Meter _meter = new("Bit.Identity.WorkloadExchange");
    private static readonly Counter<long> _unverifiedFailures =
        _meter.CreateCounter<long>("workload_exchange.unverified_failures");

    // Every verified exchange is counted here, so totals stay exact even when the per-window log line for the final
    // window is never written (no later exchange opens a new window).
    private static readonly Counter<long> _verifiedExchanges =
        _meter.CreateCounter<long>("workload_exchange.verified");

    private readonly IEventService _eventService;
    private readonly IDistributedCache _cache;
    private readonly ITokenExchangeCounterStore _counterStore;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<WorkloadExchangeAuditor> _logger;

    public WorkloadExchangeAuditor(
        IEventService eventService,
        IDistributedCache cache,
        ITokenExchangeCounterStore counterStore,
        TimeProvider timeProvider,
        ILogger<WorkloadExchangeAuditor> logger)
    {
        _eventService = eventService;
        _cache = cache;
        _counterStore = counterStore;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public void RecordUnverifiedFailure(WorkloadExchangeUnverifiedFailure reason)
    {
        try
        {
            _unverifiedFailures.Add(1, new KeyValuePair<string, object?>("reason", reason.ToString()));
            _logger.LogDebug("Workload exchange rejected before signature verification. Reason: {Reason}", reason);
        }
        catch (Exception)
        {
            // Never fail the exchange.
        }
    }

    public async Task RecordVerifiedAsync(Guid serviceAccountId, Guid organizationId, Guid? trustPolicyId,
        WorkloadExchangeOutcome outcome)
    {
        try
        {
            _verifiedExchanges.Add(1, new KeyValuePair<string, object?>("outcome", outcome.ToString()));

            var now = _timeProvider.GetUtcNow();
            var window = now.ToUnixTimeSeconds() / (long)Window.TotalSeconds;
            var policy = trustPolicyId?.ToString() ?? NoPolicy;
            var key = Key(serviceAccountId, policy, outcome, window);

            // Atomic: exactly one caller per key and window sees 1, so exactly one event is written.
            var position = await _counterStore.IncrementAsync($"{key}:first", Window * 2);
            if (position > 1)
            {
                var current = await _cache.GetStringAsync(key);
                if (current != null && long.TryParse(current, out var count))
                {
                    await _cache.SetStringAsync(key, (count + 1).ToString(), CacheOptions);
                }
                return;
            }

            await _cache.SetStringAsync(key, "1", CacheOptions);
            await SummarizePreviousWindowAsync(serviceAccountId, trustPolicyId, policy, outcome, window);

            _logger.LogInformation(
                "Workload exchange window opened. TrustPolicyId: {TrustPolicyId}, Outcome: {Outcome}, ServiceAccountId: {ServiceAccountId}, Count: {Count}",
                trustPolicyId, outcome, serviceAccountId, 1);

            await WriteEventAsync(serviceAccountId, organizationId, outcome, now.UtcDateTime);
        }
        catch (Exception ex)
        {
            // Auditing never fails an exchange. Only the type is logged so nothing sensitive can leak.
            _logger.LogWarning("Workload exchange audit failed ({ExceptionType}).", ex.GetType().Name);
        }
    }

    private async Task SummarizePreviousWindowAsync(Guid serviceAccountId, Guid? trustPolicyId, string policy,
        WorkloadExchangeOutcome outcome, long window)
    {
        var previous = await _cache.GetStringAsync(Key(serviceAccountId, policy, outcome, window - 1));
        if (previous != null && long.TryParse(previous, out var previousCount) && previousCount > 1)
        {
            _logger.LogInformation(
                "Workload exchange window closed. TrustPolicyId: {TrustPolicyId}, Outcome: {Outcome}, ServiceAccountId: {ServiceAccountId}, Count: {Count}",
                trustPolicyId, outcome, serviceAccountId, previousCount);
        }
    }

    private async Task WriteEventAsync(Guid serviceAccountId, Guid organizationId, WorkloadExchangeOutcome outcome,
        DateTime date)
    {
        try
        {
            // The service account is the subject of the event only. EventService records it as the granted service
            // account and does not also set it as the acting one (see its workload exchange handling), so the
            // exchange appears once in the service account events API.
            var serviceAccount = new ServiceAccount { Id = serviceAccountId, OrganizationId = organizationId };
            await _eventService.LogServiceAccountEventAsync(serviceAccountId, [serviceAccount], ToEventType(outcome),
                IdentityClientType.ServiceAccount, date);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Workload exchange event write failed ({ExceptionType}).", ex.GetType().Name);
        }
    }

    private static EventType ToEventType(WorkloadExchangeOutcome outcome) => outcome switch
    {
        WorkloadExchangeOutcome.Succeeded => EventType.ServiceAccount_WorkloadExchange_Succeeded,
        WorkloadExchangeOutcome.InvalidToken => EventType.ServiceAccount_WorkloadExchange_Failed_InvalidToken,
        WorkloadExchangeOutcome.NoMatchingPolicy => EventType.ServiceAccount_WorkloadExchange_Failed_NoMatchingPolicy,
        WorkloadExchangeOutcome.PolicyDenied or WorkloadExchangeOutcome.RateLimited =>
            EventType.ServiceAccount_WorkloadExchange_Failed_PolicyDenied,
        _ => throw new ArgumentOutOfRangeException(nameof(outcome)),
    };

    private static string Key(Guid serviceAccountId, string policy, WorkloadExchangeOutcome outcome, long window) =>
        $"{KeyPrefix}:{serviceAccountId:N}:{policy}:{(int)outcome}:{window}";

    // Keeps the counter for the current and the next window so the next window can summarize this one.
    private static DistributedCacheEntryOptions CacheOptions => new()
    {
        AbsoluteExpirationRelativeToNow = Window * 2,
    };
}
