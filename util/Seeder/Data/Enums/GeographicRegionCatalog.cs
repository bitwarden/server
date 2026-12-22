namespace Bit.Seeder.Data.Enums;

/// <summary>
/// Gives each <see cref="GeographicRegion"/> the Bogus locales and the countries its generated items come from.
/// </summary>
internal static class GeographicRegionCatalog
{
    extension(GeographicRegion region)
    {
        /// <summary>
        /// The Bogus locales that the names, cities and phone numbers of bank accounts, driver's licenses and
        /// passports are drawn from. Repeating an entry weights it.
        /// </summary>
        /// <remarks>
        /// About 40% of the global catch-all's entries use a non-Latin script; the weights are assumed.
        /// </remarks>
        internal IReadOnlyList<string> ItemLocales => region switch
        {
            GeographicRegion.NorthAmerica => ["en_US", "en_US", "es_MX", "fr"],
            GeographicRegion.Europe => ["en_GB", "de", "fr", "es", "it", "nl", "pl", "el"],
            GeographicRegion.AsiaPacific => ["en_AU", "en_IND", "ja", "ko", "zh_CN"],
            GeographicRegion.LatinAmerica => ["pt_BR", "es_MX", "es"],
            GeographicRegion.MiddleEast => ["ar", "fa", "tr"],
            GeographicRegion.Africa => ["en_ZA", "ar", "fr"],
            GeographicRegion.Global => ["en", "en", "en", "en", "en", "de", "pt_BR", "ar", "ru", "zh_CN", "ja", "ko"]
        };

        /// <summary>
        /// The ISO 3166-1 alpha-2 codes of the countries that bank accounts, driver's licenses and passports are
        /// issued in. The item at index <c>i</c> takes the code at <c>i % Count</c>.
        /// </summary>
        /// <remarks>
        /// The global catch-all rotates the US, European and international banking groups so each gets a third of the items
        /// </remarks>
        internal IReadOnlyList<string> ItemCountries => region switch
        {
            GeographicRegion.NorthAmerica => ["US"],
            GeographicRegion.Europe => ["GB", "DE", "FR", "ES", "IT", "NL"],
            GeographicRegion.AsiaPacific => ["AU", "IN"],
            GeographicRegion.LatinAmerica => ["BR"],
            GeographicRegion.MiddleEast => ["AE", "SA"],
            GeographicRegion.Africa => ["EG"],
            GeographicRegion.Global => ["US", "GB", "AU", "US", "DE", "IN", "US", "FR", "BR", "US", "ES", "AE", "US", "IT", "SA", "US", "NL", "EG"]
        };
    }
}
