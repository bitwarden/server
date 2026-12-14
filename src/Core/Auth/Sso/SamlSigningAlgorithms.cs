namespace Bit.Core.Sso;

public static class SamlSigningAlgorithms
{
    public const string Default = Sha256;
    public const string Sha256 = "http://www.w3.org/2001/04/xmldsig-more#rsa-sha256";
    public const string Sha384 = "http://www.w3.org/2001/04/xmldsig-more#rsa-sha384";
    public const string Sha512 = "http://www.w3.org/2001/04/xmldsig-more#rsa-sha512";
    public const string Sha1 = "http://www.w3.org/2000/09/xmldsig#rsa-sha1";

    /// <summary>
    /// A wrong URI for RSA-SHA384 that older web clients saved. .NET does not recognize it as an algorithm.
    /// </summary>
    public const string LegacySha384 = "http://www.w3.org/2000/09/xmldsig#rsa-sha384";

    /// <summary>
    /// A wrong URI for RSA-SHA512 that older web clients saved. .NET does not recognize it as an algorithm.
    /// </summary>
    public const string LegacySha512 = "http://www.w3.org/2000/09/xmldsig#rsa-sha512";

    private static readonly Dictionary<string, string> _knownToCanonical = new(StringComparer.OrdinalIgnoreCase)
    {
        [Sha256] = Sha256,
        [Sha384] = Sha384,
        [Sha512] = Sha512,
        [Sha1] = Sha1,
        [LegacySha384] = Sha384,
        [LegacySha512] = Sha512,
    };

    /// <summary>
    /// The algorithms offered for new configurations.
    /// </summary>
    public static IEnumerable<string> GetEnumerable()
    {
        yield return Sha256;
        yield return Sha384;
        yield return Sha512;
    }

    /// <summary>
    /// Returns true if <paramref name="value"/> is a signing algorithm URI that a configuration can hold:
    /// an offered algorithm, SHA-1, or a legacy URI. The comparison ignores case.
    /// </summary>
    public static bool IsKnown(string? value) => value != null && _knownToCanonical.ContainsKey(value);

    /// <summary>
    /// Returns the URI as this class defines it for a known algorithm. A legacy URI becomes the URI of the same
    /// algorithm, and a URI in another case becomes the defined case. Returns any other value unchanged.
    /// </summary>
    public static string GetCanonicalUri(string value) =>
        _knownToCanonical.TryGetValue(value, out var canonical) ? canonical : value;
}
