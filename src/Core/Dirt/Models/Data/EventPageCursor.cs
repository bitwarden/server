using System.Globalization;
using Bit.Core.Entities;

namespace Bit.Core.Models.Data;

/// <summary>
/// Where a page of events stopped, so the next page can resume after it. Events are read newest first, by date and
/// then by id, because bulk actions write many events with the same date.
/// </summary>
/// <param name="Date">The date of the last event on the page.</param>
/// <param name="Id">
/// The id of the last event on the page. Null for tokens issued before the id was included, which resume at the next
/// older date.
/// </param>
public record EventPageCursor(DateTime Date, Guid? Id)
{
    private const char _separator = '_';

    // Leaves room for the search to go just past the date, which it does to include other events on that date.
    private static readonly DateTime _maxDate = DateTime.MaxValue.AddMicroseconds(-1);

    /// <summary>The token that resumes after <paramref name="lastEvent"/>.</summary>
    public static string CreateToken(Event lastEvent) =>
        string.Create(CultureInfo.InvariantCulture, $"{lastEvent.Date.Ticks}{_separator}{lastEvent.Id:N}");

    /// <summary>
    /// Reads a continuation token. Returns null, meaning the first page, when there is no token or it is not one that
    /// was issued for events.
    /// </summary>
    public static EventPageCursor? Parse(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        var separatorIndex = token.IndexOf(_separator);
        if (separatorIndex < 0)
        {
            return ParseDateOnly(token);
        }

        if (!long.TryParse(token.AsSpan(0, separatorIndex), NumberStyles.None, CultureInfo.InvariantCulture,
                out var ticks) ||
            ticks > _maxDate.Ticks ||
            !Guid.TryParseExact(token.AsSpan(separatorIndex + 1), "N", out var id))
        {
            return null;
        }

        return new EventPageCursor(new DateTime(ticks, DateTimeKind.Utc), id);
    }

    // Integrations can store a token between runs, so ones issued before the id was included must keep working.
    private static EventPageCursor? ParseDateOnly(string token)
    {
        if (!long.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var binaryDate))
        {
            return null;
        }

        try
        {
            var date = DateTime.SpecifyKind(DateTime.FromBinary(binaryDate), DateTimeKind.Utc);
            return date > _maxDate ? null : new EventPageCursor(date, Id: null);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
