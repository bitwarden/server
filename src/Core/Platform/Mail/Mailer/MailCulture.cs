using System.Text.RegularExpressions;

namespace Bit.Core.Platform.Mail.Mailer;

#nullable enable

/// <summary>
/// Helpers for resolving localized mail templates and subjects from a culture name such as
/// <c>User.Culture</c> (e.g. <c>"es-ES"</c>).
/// </summary>
public static partial class MailCulture
{
    private const int _maxCultureLength = 35;

    [GeneratedRegex("^[a-zA-Z]{2,3}(-[a-zA-Z0-9]{2,8})*$")]
    private static partial Regex ValidCultureRegex();

    /// <summary>
    /// Returns the culture names to try, from most to least specific. For example <c>"es-ES"</c> yields
    /// <c>["es-ES", "es"]</c>. The language is lower-cased and a two-letter region is upper-cased so the
    /// result matches template file names such as <c>MyView.es-ES.html.hbs</c>.
    /// Returns an empty list when the culture is missing or not a well-formed culture name, meaning the
    /// default (English) template should be used.
    /// </summary>
    public static IReadOnlyList<string> GetCandidates(string? culture)
    {
        if (string.IsNullOrWhiteSpace(culture) || culture.Length > _maxCultureLength ||
            !ValidCultureRegex().IsMatch(culture))
        {
            return [];
        }

        var parts = culture.Split('-');
        parts[0] = parts[0].ToLowerInvariant();
        for (var i = 1; i < parts.Length; i++)
        {
            if (parts[i].Length == 2)
            {
                parts[i] = parts[i].ToUpperInvariant();
            }
        }

        var candidates = new List<string>(parts.Length);
        for (var length = parts.Length; length >= 1; length--)
        {
            candidates.Add(string.Join('-', parts, 0, length));
        }

        return candidates;
    }
}
