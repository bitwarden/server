using Bit.Seeder.Data.Enums;
using Bogus;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Data;

public class GeographicRegionCatalogTests
{
    [Theory]
    [InlineData(GeographicRegion.NorthAmerica)]
    [InlineData(GeographicRegion.Europe)]
    [InlineData(GeographicRegion.AsiaPacific)]
    [InlineData(GeographicRegion.LatinAmerica)]
    [InlineData(GeographicRegion.MiddleEast)]
    [InlineData(GeographicRegion.Africa)]
    [InlineData(GeographicRegion.Global)]
    public void ItemLocales_EveryEntry_BuildsAFakerThatReturnsAName(GeographicRegion region)
    {
        Assert.All(region.ItemLocales, locale =>
        {
            var faker = new Faker(locale) { Random = new Randomizer(42) };
            Assert.False(string.IsNullOrWhiteSpace(faker.Name.FullName()), locale);
        });
    }
}
