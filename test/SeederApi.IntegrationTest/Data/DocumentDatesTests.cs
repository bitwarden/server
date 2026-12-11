using System.Globalization;
using Bit.Seeder.Data.Generators;
using Bogus;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Data;

public class DocumentDatesTests
{
    private const string _dateFormat = "yyyy-MM-dd";

    [Theory]
    [InlineData(8)]
    [InlineData(10)]
    public void Generate_AllThreeDates_ParseAsZeroPaddedIsoDates(int validityYears)
    {
        Assert.All(Generate(validityYears), dates =>
        {
            Assert.True(DateOnly.TryParseExact(dates.DateOfBirth, _dateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _), dates.DateOfBirth);
            Assert.True(DateOnly.TryParseExact(dates.IssueDate, _dateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _), dates.IssueDate);
            Assert.True(DateOnly.TryParseExact(dates.ExpirationDate, _dateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _), dates.ExpirationDate);
        });
    }

    [Theory]
    [InlineData(8)]
    [InlineData(10)]
    public void Generate_Dates_AdultHolderAndDocumentValidOnTheAnchor(int validityYears)
    {
        var anchor = new DateOnly(DateTime.UtcNow.Year, 1, 1);

        Assert.All(Generate(validityYears), dates =>
        {
            var dateOfBirth = Parse(dates.DateOfBirth);
            var issueDate = Parse(dates.IssueDate);
            var expirationDate = Parse(dates.ExpirationDate);

            Assert.True(dateOfBirth.AddYears(18) <= issueDate, $"{dates.DateOfBirth} is under 18 on {dates.IssueDate}");
            Assert.True(issueDate < expirationDate, $"{dates.IssueDate} is not before {dates.ExpirationDate}");
            Assert.True(expirationDate >= anchor, $"{dates.ExpirationDate} is before {anchor:yyyy-MM-dd}");
        });
    }

    private static List<(string DateOfBirth, string IssueDate, string ExpirationDate)> Generate(int validityYears) =>
        Enumerable.Range(0, 1_000).Select(seed => DocumentDates.Generate(new Randomizer(seed), validityYears)).ToList();

    private static DateOnly Parse(string date) => DateOnly.ParseExact(date, _dateFormat, CultureInfo.InvariantCulture);
}
