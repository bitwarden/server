using Bit.Core.SecretsManager.Enums;

namespace Bit.Core.SecretsManager.Utilities;

public static class SecretExpiration
{
    /// <summary>
    /// A secret counts as "expiring soon" when its expiration date is this many days away or less.
    /// </summary>
    public const int ExpiringSoonThresholdDays = 30;

    /// <summary>
    /// Works out the status to show for a secret. Returns null when the secret has no expiration date.
    /// </summary>
    public static SecretExpirationStatus? GetStatus(DateTime? expiresAt, DateTime utcNow)
    {
        if (expiresAt == null)
        {
            return null;
        }

        if (expiresAt.Value <= utcNow)
        {
            return SecretExpirationStatus.Expired;
        }

        return expiresAt.Value <= utcNow.AddDays(ExpiringSoonThresholdDays)
            ? SecretExpirationStatus.ExpiringSoon
            : SecretExpirationStatus.Active;
    }

    /// <summary>
    /// Makes sure a date sent by a client is in UTC before it is checked or saved.
    /// A date sent without a time zone is treated as already being UTC.
    /// </summary>
    public static DateTime? ToUtc(DateTime? value)
    {
        if (value == null)
        {
            return null;
        }

        return value.Value.Kind switch
        {
            DateTimeKind.Utc => value.Value,
            DateTimeKind.Local => value.Value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value.Value, DateTimeKind.Utc),
        };
    }

    /// <summary>
    /// True when the date is now or earlier, so it cannot be used as a new expiration date.
    /// </summary>
    public static bool IsInThePast(DateTime expiresAt, DateTime utcNow) => expiresAt <= utcNow;
}
