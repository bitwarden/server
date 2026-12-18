namespace Bit.Core.KeyManagement;

public static class Constants
{
    public static readonly Version MinimumClientVersionForV2Encryption = new(2026, 10, 1);
    public static readonly Version MinimumDesktopClientVersionForV2Encryption = new(2026, 10, 2);

    /// <summary>
    /// The Secrets Manager SDKs (device type <c>SDK</c>) version themselves independently of the calendar-versioned
    /// Bitwarden clients. 2.2.0 is the first Secrets Manager SDK release built on an sdk-internal that can unlock V2
    /// encryption accounts.
    /// </summary>
    public static readonly Version MinimumSecretsManagerSdkClientVersionForV2Encryption = new(2, 2, 0);
}
