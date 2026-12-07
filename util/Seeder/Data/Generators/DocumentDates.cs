using System.Globalization;
using Bogus;

namespace Bit.Seeder.Data.Generators;

internal static class DocumentDates
{
    private const string _dateFormat = "yyyy-MM-dd";

    /// <summary>
    /// Draws a holder's date of birth and a document's issue and expiration dates, as zero-padded
    /// <c>yyyy-MM-dd</c> strings. The issue date falls within the <paramref name="validityYears"/> - 1 years up to
    /// 1 January of the current UTC year, the holder is 18 to 70 years old on the issue date, and the document expires
    /// one day before the issue date's anniversary <paramref name="validityYears"/> later, so it is still valid on
    /// that 1 January.
    /// </summary>
    internal static (string DateOfBirth, string IssueDate, string ExpirationDate) Generate(Randomizer random, int validityYears)
    {
        var anchor = new DateOnly(DateTime.UtcNow.Year, 1, 1);
        var issueDate = anchor.AddDays(-random.Int(0, anchor.DayNumber - anchor.AddYears(1 - validityYears).DayNumber));

        var youngest = issueDate.AddYears(-18);
        var dateOfBirth = youngest.AddDays(-random.Int(0, youngest.DayNumber - issueDate.AddYears(-70).DayNumber));

        var expirationDate = issueDate.AddYears(validityYears).AddDays(-1);

        return (Format(dateOfBirth), Format(issueDate), Format(expirationDate));
    }

    private static string Format(DateOnly date) => date.ToString(_dateFormat, CultureInfo.InvariantCulture);
}
