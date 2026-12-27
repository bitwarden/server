using Bit.Seeder.Data.Generators;
using Bogus;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Data;

public class DocumentDatesTests
{
    [Theory]
    [InlineData(8)]
    [InlineData(10)]
    public void Generate_Dates_AdultHolderAndDocumentValidOnTheAnchor(int validityYears)
    {
        var anchor = new DateOnly(DateTime.UtcNow.Year, 1, 1);

        Assert.All(Generate(validityYears), dates =>
        {
            Assert.True(dates.DateOfBirth.AddYears(18) <= dates.IssueDate, $"{dates.DateOfBirth} is under 18 on {dates.IssueDate}");
            Assert.True(dates.IssueDate < dates.ExpirationDate, $"{dates.IssueDate} is not before {dates.ExpirationDate}");
            Assert.True(dates.ExpirationDate >= anchor, $"{dates.ExpirationDate} is before {anchor:yyyy-MM-dd}");
        });
    }

    private static List<(DateOnly DateOfBirth, DateOnly IssueDate, DateOnly ExpirationDate)> Generate(int validityYears) =>
        Enumerable.Range(0, 1_000).Select(seed => DocumentDates.Generate(new Randomizer(seed), validityYears)).ToList();
}
