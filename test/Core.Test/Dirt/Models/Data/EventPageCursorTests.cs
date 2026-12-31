using Bit.Core.Entities;
using Bit.Core.Models.Data;
using Xunit;

namespace Bit.Core.Test.Dirt.Models.Data;

public class EventPageCursorTests
{
    private static readonly DateTime _date = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc).AddTicks(1234567);

    [Theory]
    [InlineData(DateTimeKind.Utc)]
    [InlineData(DateTimeKind.Unspecified)] // SQL Server dates are read without a kind
    public void Parse_CreatedToken_ReturnsTheEventsDateAndId(DateTimeKind kind)
    {
        var lastEvent = new Event { Id = Guid.NewGuid(), Date = DateTime.SpecifyKind(_date, kind) };

        var cursor = EventPageCursor.Parse(EventPageCursor.CreateToken(lastEvent));

        Assert.NotNull(cursor);
        Assert.Equal(_date, cursor.Date);
        Assert.Equal(DateTimeKind.Utc, cursor.Date.Kind);
        Assert.Equal(lastEvent.Id, cursor.Id);
    }

    [Fact]
    public void CreateToken_NeedsNoUrlEncoding()
    {
        // Clients put the token in the query string without encoding it.
        var token = EventPageCursor.CreateToken(new Event { Id = Guid.NewGuid(), Date = _date });

        Assert.Equal(token, Uri.EscapeDataString(token));
    }

    [Theory]
    [InlineData(DateTimeKind.Utc)]
    [InlineData(DateTimeKind.Unspecified)]
    public void Parse_DateOnlyToken_ReturnsTheDateWithoutAnId(DateTimeKind kind)
    {
        var token = DateTime.SpecifyKind(_date, kind).ToBinary().ToString();

        var cursor = EventPageCursor.Parse(token);

        Assert.NotNull(cursor);
        Assert.Equal(_date, cursor.Date);
        Assert.Equal(DateTimeKind.Utc, cursor.Date.Kind);
        Assert.Null(cursor.Id);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("not-a-token")]
    [InlineData("4611686018427387903")] // A number, but not a date
    [InlineData("3155378975999999999")] // The latest possible date, which leaves no room to search past it
    [InlineData("3155378975999999999_0f8fad5bd9cb469fa16570867728950e")]
    [InlineData("_")]
    [InlineData("639000000000000000_")]
    [InlineData("639000000000000000_not-an-id")]
    [InlineData("_0f8fad5bd9cb469fa16570867728950e")]
    [InlineData("-1_0f8fad5bd9cb469fa16570867728950e")]
    [InlineData("9223372036854775807_0f8fad5bd9cb469fa16570867728950e")]
    public void Parse_MissingOrUnrecognizedToken_ReturnsNull(string? token)
    {
        Assert.Null(EventPageCursor.Parse(token));
    }
}
