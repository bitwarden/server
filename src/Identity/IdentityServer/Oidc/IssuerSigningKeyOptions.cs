namespace Bit.Identity.IdentityServer.Oidc;

/// <summary>
/// Settings for fetching issuer metadata and signing keys. Limits are clamped to the maximums below.
/// </summary>
public class IssuerSigningKeyOptions
{
    public static readonly TimeSpan MaxAutomaticRefreshInterval = TimeSpan.FromHours(1);
    public static readonly TimeSpan MinAutomaticRefreshInterval = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan MaxKeyAgeLimit = TimeSpan.FromHours(24);

    /// <summary>Per-request timeout.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Maximum response body size in bytes.</summary>
    public int MaxResponseBytes { get; set; } = 64 * 1024;

    /// <summary>Background refresh interval. Never more than one hour.</summary>
    public TimeSpan AutomaticRefreshInterval { get; set; } = MaxAutomaticRefreshInterval;

    /// <summary>Minimum time between unknown-kid triggered refreshes.</summary>
    public TimeSpan UnknownKeyRefreshInterval { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Cached keys older than this fail closed. Never more than 24 hours.</summary>
    public TimeSpan MaxKeyAge { get; set; } = MaxKeyAgeLimit;

    /// <summary>Upper bound on distinct issuers cached in memory.</summary>
    public int MaxIssuers { get; set; } = 1000;

    internal TimeSpan EffectiveAutomaticRefreshInterval =>
        Clamp(AutomaticRefreshInterval, MinAutomaticRefreshInterval, MaxAutomaticRefreshInterval);

    internal TimeSpan EffectiveMaxKeyAge => MaxKeyAge <= TimeSpan.Zero || MaxKeyAge > MaxKeyAgeLimit
        ? MaxKeyAgeLimit
        : MaxKeyAge;

    private static TimeSpan Clamp(TimeSpan value, TimeSpan min, TimeSpan max) =>
        value < min ? min : value > max ? max : value;
}
