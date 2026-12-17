namespace Bit.Identity.IdentityServer.Oidc;

/// <summary>
/// URL rules for admin-supplied issuer and jwks_uri values: https only, port 443, DNS host names only
/// (no IP literals), no user info, no query or fragment.
/// </summary>
internal static class IssuerUrlRules
{
    public static bool TryParse(string? value, out Uri uri)
    {
        uri = null!;
        if (string.IsNullOrWhiteSpace(value) ||
            !Uri.TryCreate(value, UriKind.Absolute, out var parsed) ||
            !IsAllowed(parsed))
        {
            return false;
        }

        uri = parsed;
        return true;
    }

    public static bool IsAllowed(Uri uri) =>
        uri.IsAbsoluteUri &&
        uri.Scheme == Uri.UriSchemeHttps &&
        uri.Port == 443 &&
        uri.HostNameType == UriHostNameType.Dns &&
        string.IsNullOrEmpty(uri.UserInfo) &&
        string.IsNullOrEmpty(uri.Query) &&
        string.IsNullOrEmpty(uri.Fragment) &&
        !uri.OriginalString.Contains('@');

    public static bool SameOrigin(Uri a, Uri b) =>
        a.Scheme == b.Scheme &&
        a.Port == b.Port &&
        string.Equals(a.IdnHost, b.IdnHost, StringComparison.OrdinalIgnoreCase);
}
