using System.Globalization;

namespace Bit.Services.Pam.Governance.Models;

/// <summary>One page of a governance list, with the size of the whole list.</summary>
public record GovernancePage<T>(IReadOnlyList<T> Items, int TotalCount, int? NextOffset)
{
    public static GovernancePage<T> Slice(IReadOnlyList<T> all, int offset, int pageSize)
    {
        var items = all.Skip(offset).Take(pageSize).ToList();
        var next = offset + items.Count;
        return new GovernancePage<T>(items, all.Count, next < all.Count ? next : null);
    }
}

/// <summary>
/// The opaque continuation token of the governance lists. These lists are computed in memory per request, so the token
/// is a position in the stable sort order rather than a database cursor.
/// </summary>
public static class GovernancePaging
{
    public const int DefaultPageSize = 100;
    public const int MaxPageSize = 500;

    private const string Prefix = "g1.";

    public static string? Encode(int? nextOffset) =>
        nextOffset is { } offset ? string.Create(CultureInfo.InvariantCulture, $"{Prefix}{offset}") : null;

    /// <summary>Reads a token back into an offset. A missing token is offset 0; anything this did not issue is
    /// rejected.</summary>
    public static bool TryDecode(string? token, out int offset)
    {
        offset = 0;
        if (string.IsNullOrEmpty(token))
        {
            return true;
        }

        return token.StartsWith(Prefix, StringComparison.Ordinal)
            && int.TryParse(token.AsSpan(Prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out offset);
    }
}
