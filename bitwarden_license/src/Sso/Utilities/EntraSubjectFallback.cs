using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models.Data;
using Duende.IdentityModel;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;

namespace Bit.Sso.Utilities;

internal sealed record EntraSubjectFallback(string Issuer, Guid TenantId, Guid ClientId)
{
    internal static bool IsObjectId(string type) =>
        type is "oid" or "http://schemas.microsoft.com/identity/claims/objectidentifier";

    internal static EntraSubjectFallback? From(SsoConfigurationData config)
    {
        var authority = config.Authority?.TrimEnd('/');
        if (config.ConfigType != SsoType.OpenIdConnect || !config.GetAdditionalUserIdClaimTypes().Any(IsObjectId) ||
            !Guid.TryParseExact(config.ClientId, "D", out var clientId) ||
            !Uri.TryCreate(authority, UriKind.Absolute, out var uri) ||
            !Guid.TryParseExact(uri.Segments.ElementAtOrDefault(1)?.TrimEnd('/'), "D", out var tenantId))
        {
            return null;
        }

        var tenantAuthority = $"https://login.microsoftonline.com/{tenantId}";
        var v2Authority = $"{tenantAuthority}/v2.0";
        var matches = StringComparer.OrdinalIgnoreCase;
        if (!string.IsNullOrEmpty(config.MetadataAddress) &&
            !matches.Equals(config.MetadataAddress, $"{authority}/.well-known/openid-configuration"))
        {
            return null;
        }

        if (matches.Equals(authority, v2Authority))
        {
            return new(v2Authority, tenantId, clientId);
        }
        return matches.Equals(authority, tenantAuthority)
            ? new($"https://sts.windows.net/{tenantId}/", tenantId, clientId)
            : null;
    }

    // Only the OIDC handler writes this property, from the validated ID token, before UserInfo
    // claim processing. The protected external ticket must match the registration still in use.
    internal string SubjectKey(string scheme, string oid) => $".entra-sub/{scheme}/{Issuer}/{ClientId}/{oid}";

    internal Task RecordValidatedSubject(TokenValidatedContext context)
    {
        var token = context.SecurityToken;
        var oid = token.Claims.SingleOrDefault(c => IsObjectId(c.Type))?.Value;
        var tid = token.Claims.SingleOrDefault(c => c.Type == "tid")?.Value;
        var subject = token.Claims.SingleOrDefault(c => c.Type == JwtClaimTypes.Subject)?.Value;
        if (string.Equals(token.Issuer, Issuer, StringComparison.OrdinalIgnoreCase) &&
            token.Audiences.SequenceEqual([ClientId.ToString()], StringComparer.OrdinalIgnoreCase) &&
            Guid.TryParseExact(tid, "D", out var tenantId) && tenantId == TenantId &&
            Guid.TryParseExact(oid, "D", out _) && !string.IsNullOrWhiteSpace(subject) && subject.Length <= 255)
        {
            context.Properties!.SetString(SubjectKey(context.Scheme.Name, oid!), subject);
        }
        return Task.CompletedTask;
    }
}
