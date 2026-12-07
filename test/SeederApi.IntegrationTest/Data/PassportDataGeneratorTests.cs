using Bit.Seeder.Data.Enums;
using Bit.Seeder.Data.Generators;
using Bit.Seeder.Models;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Data;

public class PassportDataGeneratorTests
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
        var countries = Generate(region, 36).Select(passport => passport.IssuingCountry).Distinct().Order();

        Assert.Equal(expectedCountries, string.Join('|', countries));
    }

    [Fact]
    public void GenerateByIndex_PassportType_IsP()
    {
        Assert.All(Generate(GeographicRegion.Global, 36), passport => Assert.Equal("P", passport.PassportType));
    }

    [Fact]
    public void GenerateByIndex_PassportNumber_IsTwoLettersNineNonZeroDigitsAndALetter()
    {
        Assert.All(Generate(GeographicRegion.Global, 200), passport => Assert.Matches("^[A-Z]{2}[1-9]{9}[A-Z]$", passport.PassportNumber));
    }

    private static List<PassportViewDto> Generate(GeographicRegion region, int count)
    {
        var generator = new PassportDataGenerator(_seed, region);
        return Enumerable.Range(0, count).Select(generator.GenerateByIndex).ToList();
    }
}
