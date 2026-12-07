using System.Diagnostics.CodeAnalysis;

namespace Bit.Core.Utilities;

#nullable enable

/// <summary>
/// Allow-list of cultures that can be stored in <c>User.Culture</c>. It mirrors the translation locales supported by
/// the Bitwarden clients (<c>libs/common/src/platform/services/translation.service.ts</c>), so the language a user
/// picks in a client (or that the client resolves from the browser/OS) can be stored and used for emails.
/// </summary>
public static class SupportedUserCultures
{
    public const string Default = "en";

    public static readonly IReadOnlyList<string> All =
    [
        "af", "ar", "az", "be", "bg", "bn", "bs", "ca", "cs", "cy", "da", "de", "el", "en", "en-GB", "en-IN", "eo",
        "es", "et", "eu", "fa", "fi", "fil", "fr", "gl", "he", "hi", "hr", "hu", "id", "it", "ja", "ka", "km", "kn",
        "ko", "lt", "lv", "me", "ml", "mr", "my", "nb", "ne", "nl", "nn", "or", "pl", "pt-BR", "pt-PT", "ro", "ru",
        "si", "sk", "sl", "sr", "sv", "ta", "te", "th", "tr", "uk", "vi", "zh-CN", "zh-TW",
    ];

    private const int _maxInputLength = 35;

    private static readonly Dictionary<string, string> _lookup =
        All.ToDictionary(culture => culture, culture => culture, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Normalizes a culture such as <c>"es_ES"</c>, <c>"ES-es"</c> or <c>"pt-br"</c> to a supported culture.
    /// An exact match wins (<c>"pt-br"</c> → <c>"pt-BR"</c>); otherwise the language alone is used when supported
    /// (<c>"es-ES"</c> → <c>"es"</c>). Anything else is rejected.
    /// </summary>
    public static bool TryNormalize(string? value, [NotNullWhen(true)] out string? culture)
    {
        culture = null;
        if (string.IsNullOrWhiteSpace(value) || value.Length > _maxInputLength)
        {
            return false;
        }

        var candidate = value.Trim().Replace('_', '-');
        if (_lookup.TryGetValue(candidate, out culture))
        {
            return true;
        }

        var separatorIndex = candidate.IndexOf('-');
        return separatorIndex > 0 && _lookup.TryGetValue(candidate[..separatorIndex], out culture);
    }

    /// <summary>
    /// Returns the first supported culture from an ordered list of preferred languages (for example the
    /// <c>Accept-Language</c> header, highest quality first), or null when none is supported.
    /// </summary>
    public static string? FirstSupported(IEnumerable<string?> preferredLanguages)
    {
        foreach (var language in preferredLanguages)
        {
            if (TryNormalize(language, out var culture))
            {
                return culture;
            }
        }

        return null;
    }
}
