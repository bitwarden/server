using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Bit.Core.Auth.Services;

namespace Bit.Identity.IdentityServer.Oidc;

/// <summary>
/// Fetches and caches signing keys for admin-configured OIDC issuers. Metadata is fetched lazily, only for issuers
/// that pass URL validation, and every failure is reported to callers as <c>null</c> without detail.
/// </summary>
public sealed class IssuerSigningKeyProvider : IIssuerSigningKeyProvider
{
    public const string HttpClientName = "OidcIssuerMetadata";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly IssuerSigningKeyOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<IssuerSigningKeyProvider> _logger;
    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _negative = new(StringComparer.Ordinal);
    private readonly object _evictionLock = new();

    internal static readonly TimeSpan NegativeCacheTtl = TimeSpan.FromMinutes(1);
    internal const int NegativeCacheMaxEntries = 256;
    internal static readonly TimeSpan IdleEviction = TimeSpan.FromHours(24);

    public IssuerSigningKeyProvider(
        IHttpClientFactory httpClientFactory,
        IOptions<IssuerSigningKeyOptions> options,
        TimeProvider timeProvider,
        ILogger<IssuerSigningKeyProvider> logger)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<IReadOnlyList<SecurityKey>?> GetSigningKeysAsync(string issuer, string? keyId = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            // Validate before any network activity or cache growth.
            if (!IssuerUrlRules.TryParse(issuer, out var issuerUri))
            {
                return null;
            }

            var now = _timeProvider.GetUtcNow();
            if (IsNegativelyCached(issuer, now))
            {
                return null;
            }

            Entry entry;
            List<SecurityKey> keys;
            if (_entries.TryGetValue(issuer, out var existing))
            {
                entry = existing;
                entry.Touch(now);
                keys = await GetKeysAsync(entry, cancellationToken);
            }
            else
            {
                // Only a successful fetch earns a long-lived slot; failures go to the small negative cache.
                var candidate = CreateEntry(issuer, issuerUri);
                try
                {
                    keys = await GetKeysAsync(candidate, cancellationToken);
                }
                catch
                {
                    AddNegative(issuer, _timeProvider.GetUtcNow());
                    throw;
                }

                entry = Promote(issuer, candidate);
            }

            if (keyId != null && !keys.Any(k => k.KeyId == keyId))
            {
                // Rate limited by ConfigurationManager.RefreshInterval, so random kids cannot force fetches.
                entry.Manager.RequestRefresh();
                keys = await GetKeysAsync(entry, cancellationToken);
            }

            return IsExpired(entry) ? null : keys;
        }
        catch (Exception ex)
        {
            // Never surface fetch or SSRF error text; log only the exception type.
            _logger.LogWarning("Unable to obtain OIDC issuer signing keys ({ErrorType}).", ex.GetType().Name);
            return null;
        }
    }

    private async Task<List<SecurityKey>> GetKeysAsync(Entry entry, CancellationToken cancellationToken)
    {
        var configuration = await entry.Manager.GetConfigurationAsync(cancellationToken);
        if (IsExpired(entry))
        {
            throw new IssuerFetchException();
        }

        var keys = IssuerMetadataValidator.GetUsableKeys(configuration);
        return keys.Count == 0 ? throw new IssuerFetchException() : keys;
    }

    private bool IsExpired(Entry entry)
    {
        var last = entry.Validator.LastSuccess;
        return last == null || _timeProvider.GetUtcNow() - last.Value > _options.EffectiveMaxKeyAge;
    }

    private bool IsNegativelyCached(string issuer, DateTimeOffset now)
    {
        if (!_negative.TryGetValue(issuer, out var expiry))
        {
            return false;
        }

        if (expiry > now)
        {
            return true;
        }

        _negative.TryRemove(issuer, out _);
        return false;
    }

    private void AddNegative(string issuer, DateTimeOffset now)
    {
        if (_negative.Count >= NegativeCacheMaxEntries)
        {
            foreach (var kv in _negative.Where(kv => kv.Value <= now).ToList())
            {
                _negative.TryRemove(kv.Key, out _);
            }

            if (_negative.Count >= NegativeCacheMaxEntries)
            {
                var oldest = _negative.MinBy(kv => kv.Value).Key;
                _negative.TryRemove(oldest, out _);
            }
        }

        _negative[issuer] = now + NegativeCacheTtl;
    }

    /// <summary>
    /// Stores a successfully fetched issuer. When the cache is full the least recently used (or long idle) entry is
    /// evicted, so a legitimate issuer is never refused.
    /// </summary>
    private Entry Promote(string issuer, Entry candidate)
    {
        lock (_evictionLock)
        {
            var now = _timeProvider.GetUtcNow();
            candidate.Touch(now);
            if (_entries.TryGetValue(issuer, out var raced))
            {
                return raced;
            }

            if (_entries.Count >= Math.Max(1, _options.MaxIssuers))
            {
                foreach (var kv in _entries.Where(kv => now - kv.Value.LastUsed > IdleEviction).ToList())
                {
                    _entries.TryRemove(kv.Key, out _);
                }

                while (_entries.Count >= Math.Max(1, _options.MaxIssuers))
                {
                    var lru = _entries.MinBy(kv => kv.Value.LastUsedTicks).Key;
                    _entries.TryRemove(lru, out _);
                }
            }

            _entries[issuer] = candidate;
            return candidate;
        }
    }

    private Entry CreateEntry(string issuer, Uri issuerUri)
    {
        var discoveryUri = new Uri(issuer.TrimEnd('/') + "/.well-known/openid-configuration");
        var validator = new IssuerMetadataValidator(issuer, issuerUri, _timeProvider);
        var retriever = new IssuerMetadataRetriever(_httpClientFactory, issuer, issuerUri, discoveryUri, _options);
        var manager = new ConfigurationManager<OpenIdConnectConfiguration>(
            discoveryUri.AbsoluteUri,
            new OpenIdConnectConfigurationRetriever(),
            retriever,
            validator)
        {
            AutomaticRefreshInterval = _options.EffectiveAutomaticRefreshInterval,
            RefreshInterval = _options.UnknownKeyRefreshInterval < ConfigurationManager<OpenIdConnectConfiguration>.MinimumRefreshInterval
                ? ConfigurationManager<OpenIdConnectConfiguration>.MinimumRefreshInterval
                : _options.UnknownKeyRefreshInterval,
        };
        return new Entry(manager, validator);
    }

    private sealed class Entry(ConfigurationManager<OpenIdConnectConfiguration> manager, IssuerMetadataValidator validator)
    {
        private long _lastUsedTicks;

        public ConfigurationManager<OpenIdConnectConfiguration> Manager { get; } = manager;
        public IssuerMetadataValidator Validator { get; } = validator;
        public long LastUsedTicks => Interlocked.Read(ref _lastUsedTicks);
        public DateTimeOffset LastUsed => new(LastUsedTicks, TimeSpan.Zero);

        public void Touch(DateTimeOffset now) => Interlocked.Exchange(ref _lastUsedTicks, now.UtcTicks);
    }
}
