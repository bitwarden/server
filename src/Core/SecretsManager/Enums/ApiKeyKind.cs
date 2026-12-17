namespace Bit.Core.SecretsManager.Enums;

public enum ApiKeyKind : byte
{
    /// <summary>
    /// Access token. May only be used with the client credentials grant.
    /// </summary>
    AccessToken = 0,
    /// <summary>
    /// Decrypt-only key. May only be used with the token exchange grant.
    /// </summary>
    DecryptOnly = 1,
}
