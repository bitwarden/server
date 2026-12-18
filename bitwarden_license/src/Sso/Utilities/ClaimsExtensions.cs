using System.Security.Claims;
using System.Text.RegularExpressions;

namespace Bit.Sso.Utilities;

public static class ClaimsExtensions
{
    private static readonly Regex _normalizeTextRegEx =
        new Regex(@"[^a-zA-Z]", RegexOptions.CultureInvariant | RegexOptions.Singleline);

    /// <summary>
    /// Returns the value of the first claim whose type matches one of <paramref name="possibleNames"/>.
    /// The order of <paramref name="possibleNames"/> sets the precedence. For each name, the first matching claim
    /// in the order of <paramref name="claims"/> wins.
    /// </summary>
    /// <remarks>
    /// A claim type that is a URI, for example the SAML attribute name <c>urn:oid:0.9.2342.19200300.100.1.3</c>,
    /// matches only the same URI. The comparison ignores case. Any claim type that contains a colon is a URI.
    /// Other claim types match after the comparison removes all characters that are not letters, so <c>e-mail</c>
    /// matches <c>email</c>. A claim type that contains no ASCII letters, for example <c>почта</c>, matches only
    /// the same claim type.
    /// </remarks>
    public static string? GetFirstMatch(this IEnumerable<Claim> claims, params string[] possibleNames)
    {
        return GetFirstMatch(claims, NormalizeExceptUris, possibleNames);
    }

    /// <summary>
    /// Returns the value of the first claim whose type matches one of <paramref name="possibleNames"/>, after the
    /// comparison removes all characters that are not letters from every claim type, URIs included.
    /// Use this method only while <see cref="Core.FeatureFlagKeys.PM43656_EnableStrictClaimTypeMatching"/> is
    /// off. Remove it with the flag.
    /// </summary>
    /// <remarks>
    /// This method keeps the matching behavior from before strict matching. A claim type that contains no ASCII
    /// letters becomes empty, so it matches any other claim type that contains no ASCII letters.
    /// </remarks>
    public static string? GetFirstMatchByLettersOnly(this IEnumerable<Claim> claims, params string[] possibleNames)
    {
        return GetFirstMatch(claims, NormalizeLettersOnly, possibleNames);
    }

    private static string? GetFirstMatch(
        IEnumerable<Claim> claims, Func<string, string> normalize, string[] possibleNames)
    {
        var normalizedClaims = claims.Select(c => (Type: normalize(c.Type), c.Value)).ToList();

        // Order of precedence is by passed in names
        foreach (var name in possibleNames.Select(normalize))
        {
            // Second by order of claims (find claim by name)
            foreach (var claim in normalizedClaims)
            {
                if (ClaimTypesMatch(claim.Type, name))
                {
                    return claim.Value;
                }
            }
        }
        return null;
    }

    private static bool ClaimTypesMatch(string claimType, string name)
    {
        return string.Equals(claimType, name, StringComparison.OrdinalIgnoreCase) ||
            (string.IsNullOrWhiteSpace(claimType) && string.IsNullOrWhiteSpace(name));
    }

    /// <summary>
    /// Returns a URI unchanged. For other text, removes all characters that are not ASCII letters. If no ASCII
    /// letters remain, returns <paramref name="text"/> unchanged, so that two different claim types do not both
    /// become empty and match.
    /// </summary>
    private static string NormalizeExceptUris(string text)
    {
        if (IsUri(text))
        {
            return text;
        }
        var normalized = NormalizeLettersOnly(text);
        return string.IsNullOrEmpty(normalized) ? text : normalized;
    }

    /// <summary>
    /// Removes all characters that are not ASCII letters from <paramref name="text"/>. If no ASCII letters remain,
    /// returns an empty string.
    /// </summary>
    private static string NormalizeLettersOnly(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return text;
        }
        return _normalizeTextRegEx.Replace(text, string.Empty);
    }

    private static bool IsUri(string text)
    {
        return !string.IsNullOrWhiteSpace(text) && text.Contains(':');
    }
}
