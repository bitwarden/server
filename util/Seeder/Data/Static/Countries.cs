namespace Bit.Seeder.Data.Static;

/// <summary>
/// Country data shown in generated items.
/// </summary>
internal static class Countries
{
    /// <summary>
    /// English country names keyed by ISO 3166-1 alpha-2 code.
    /// </summary>
    internal static readonly Dictionary<string, string> Names = new()
    {
        ["US"] = "United States",
        ["GB"] = "United Kingdom",
        ["DE"] = "Germany",
        ["FR"] = "France",
        ["ES"] = "Spain",
        ["IT"] = "Italy",
        ["NL"] = "Netherlands",
        ["AU"] = "Australia",
        ["IN"] = "India",
        ["BR"] = "Brazil",
        ["AE"] = "United Arab Emirates",
        ["SA"] = "Saudi Arabia",
        ["EG"] = "Egypt"
    };
}
