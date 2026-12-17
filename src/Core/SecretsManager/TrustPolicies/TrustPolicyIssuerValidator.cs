using System.Net;

namespace Bit.Core.SecretsManager.TrustPolicies;

/// <summary>
/// Syntax-only validation of an OIDC issuer URL. Never performs any network access.
/// </summary>
public static class TrustPolicyIssuerValidator
{
    public const int MaxLength = 2000;

    public static bool IsValid(string? issuerUrl)
    {
        if (string.IsNullOrWhiteSpace(issuerUrl) || issuerUrl.Length > MaxLength || issuerUrl != issuerUrl.Trim())
        {
            return false;
        }

        // Uri drops an empty query/fragment, so reject the delimiters on the raw string.
        if (issuerUrl.Contains('?') || issuerUrl.Contains('#'))
        {
            return false;
        }

        if (!Uri.TryCreate(issuerUrl, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (uri.Scheme != Uri.UriSchemeHttps || uri.Port != 443)
        {
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo) || issuerUrl.Contains('@'))
        {
            return false;
        }

        // Rejects IPv4/IPv6 literals, including bracketed IPv6 and shorthand forms Uri normalizes.
        if (uri.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6 || IPAddress.TryParse(uri.Host, out _))
        {
            return false;
        }

        return uri.HostNameType == UriHostNameType.Dns;
    }
}
