namespace Bit.Identity.IdentityServer.Enums;

/// <summary>
/// A class containing custom grant types used in the Bitwarden IdentityServer implementation
/// </summary>
public static class CustomGrantTypes
{
    public const string SendAccess = "send_access";
    // TODO: PM-24471 replace magic string with a constant for webauthn
    public const string WebAuthn = "webauthn";
    /// <summary>RFC 8693 token exchange, used by Secrets Manager decrypt-only keys.</summary>
    public const string TokenExchange = "urn:ietf:params:oauth:grant-type:token-exchange";
}
