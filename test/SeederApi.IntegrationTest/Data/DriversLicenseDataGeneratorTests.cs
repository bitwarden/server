using Bit.Seeder.Data.Enums;
using Bit.Seeder.Data.Generators;
using Bit.Seeder.Models;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Data;

public class DriversLicenseDataGeneratorTests
{
    private const int _seed = 42;

    [Theory]
    [InlineData(GeographicRegion.NorthAmerica, "United States")]
    [InlineData(GeographicRegion.Europe, "France|Germany|Italy|Netherlands|Spain|United Kingdom")]
    [InlineData(GeographicRegion.AsiaPacific, "Australia|India")]
    [InlineData(GeographicRegion.LatinAmerica, "Brazil")]
    [InlineData(GeographicRegion.MiddleEast, "Saudi Arabia|United Arab Emirates")]
    [InlineData(GeographicRegion.Africa, "Egypt")]
    [InlineData(GeographicRegion.Global, "Australia|Brazil|Egypt|France|Germany|India|Italy|Netherlands|Saudi Arabia|Spain|United Arab Emirates|United Kingdom|United States")]
    public void GenerateByIndex_Region_GivesOnlyItsOwnCountries(GeographicRegion region, string expectedCountries)
    {
        var countries = Generate(region, 36).Select(license => license.IssuingCountry).Distinct().Order();

        Assert.Equal(expectedCountries, string.Join('|', countries));
    }

    [Fact]
    public void GenerateByIndex_LicenseNumber_IsALetterThenNineToElevenDigits()
    {
        Assert.All(Generate(GeographicRegion.Global, 200), license => Assert.Matches("^[A-Z][0-9]{9,11}$", license.LicenseNumber));
    }

    [Fact]
    public void GenerateByIndex_LicenseNumber_UsesAllThreeLengths()
    {
        var lengths = Generate(GeographicRegion.Global, 200).Select(license => license.LicenseNumber!.Length).Distinct().Order();

        Assert.Equal(new[] { 10, 11, 12 }, lengths);
    }

    private static List<DriversLicenseViewDto> Generate(GeographicRegion region, int count)
    {
        var generator = new DriversLicenseDataGenerator(_seed, region);
        return Enumerable.Range(0, count).Select(generator.GenerateByIndex).ToList();
    }
}
