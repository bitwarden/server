using System.Globalization;
using Bit.DataMigrations;
using Xunit;

namespace Bit.Infrastructure.IntegrationTest.DataMigrations;

public class DataMigrationSqlTests
{
    private static DataMigrationSql Sql(bool sqlServer, string destination = "A") =>
        new(identifier => $"[{identifier}]", sqlServer, "T", "Id", "A", destination);

    [Fact]
    public void UpdateFromJson_UpdatesFromAKeyedTableVariableTypedFromTheTable()
    {
        Assert.Equal(
            """
            SET NOCOUNT ON;
            DECLARE @c TABLE (k uniqueidentifier NOT NULL PRIMARY KEY, n varchar(30), o varchar(30));
            INSERT @c (k, n, o) SELECT k, n, o FROM OPENJSON({0}) WITH (k uniqueidentifier '$.k', n varchar(30) '$.n', o varchar(30) '$.o');
            SET NOCOUNT OFF;
            UPDATE t SET [A] = j.n FROM [T] t JOIN @c j ON t.[Id] = j.k AND (t.[A] = j.o OR (t.[A] IS NULL AND j.o IS NULL));
            """,
            Sql(sqlServer: true).UpdateFromJson("varchar(30)", "varchar(30)"));
    }

    [Fact]
    public void UpdateFromJson_ToADestination_WritesItIfTheColumnIsUnchanged()
    {
        Assert.Equal(
            """
            SET NOCOUNT ON;
            DECLARE @c TABLE (k uniqueidentifier NOT NULL PRIMARY KEY, n varchar(max), o nvarchar(max));
            INSERT @c (k, n, o) SELECT k, n, o FROM OPENJSON({0}) WITH (k uniqueidentifier '$.k', n varchar(max) '$.n', o nvarchar(max) '$.o');
            SET NOCOUNT OFF;
            UPDATE t SET [B] = j.n FROM [T] t JOIN @c j ON t.[Id] = j.k AND (t.[A] = j.o OR (t.[A] IS NULL AND j.o IS NULL));
            """,
            Sql(sqlServer: true, destination: "B").UpdateFromJson("varchar(max)", "nvarchar(max)"));
    }

    [Theory]
    [InlineData("A", "a", "b", "UPDATE [T] SET [A] = {1} WHERE [Id] = {0} AND [A] = {2}")]
    [InlineData("A", null, "b", "UPDATE [T] SET [A] = {1} WHERE [Id] = {0} AND [A] IS NULL")]
    [InlineData("A", "a", null, "UPDATE [T] SET [A] = NULL WHERE [Id] = {0} AND [A] = {1}")]
    [InlineData("B", "a", "b", "UPDATE [T] SET [B] = {1} WHERE [Id] = {0} AND [A] = {2}")]
    [InlineData("B", null, null, "UPDATE [T] SET [B] = NULL WHERE [Id] = {0} AND [A] IS NULL")]
    public void UpdateRow_WritesTheDestinationIfTheColumnIsUnchanged_NullsAsLiterals(string destination, string? value,
        string? after, string expected)
    {
        var (sql, args) = Sql(sqlServer: false, destination).UpdateRow(Guid.Empty, value, after);

        Assert.Equal(expected, sql);
        Assert.Equal(new object?[] { Guid.Empty, after, value }.OfType<object>(), args);
    }

    [Fact]
    public void Select_ReadsFromTheCursorThroughTheRangeEndPerProvider()
    {
        Assert.Equal("SELECT TOP (5) [Id] AS [Id], [A] AS [Value] FROM [T] WHERE [Id] >= {0} AND [Id] <= {1} ORDER BY [Id]",
            Sql(sqlServer: true).Select(5));
        Assert.Equal("SELECT [Id] AS [Id], [A] AS [Value] FROM [T] WHERE [Id] >= {0} AND [Id] <= {1} ORDER BY [Id] LIMIT 5",
            Sql(sqlServer: false).Select(5));
    }

    [Fact]
    public void Select_ToADestination_AlsoReadsItsCurrentValue()
    {
        Assert.Equal(
            "SELECT TOP (5) [Id] AS [Id], [A] AS [Value], [B] AS [Current] FROM [T] WHERE [Id] >= {0} AND [Id] <= {1} ORDER BY [Id]",
            Sql(sqlServer: true, destination: "B").Select(5));
    }

    [Theory]
    [InlineData("A", true)]
    [InlineData("B", false)]
    [InlineData("a", false)]
    public void InPlace_OnlyWhenTheDestinationIsExactlyTheColumn(string destination, bool inPlace)
    {
        Assert.Equal(inPlace, Sql(sqlServer: true, destination).InPlace);
    }

    [Theory]
    [InlineData(10, 3, new long[] { 4, 4, 2 })]
    [InlineData(9, 3, new long[] { 3, 3, 3 })]
    [InlineData(13, 3, new long[] { 5, 5, 3 })]
    [InlineData(2, 3, new long[] { 2 })]
    [InlineData(1, 1, new long[] { 1 })]
    public void Partitions_CoverEveryRowOnce(int count, int partitions, long[] sizes)
    {
        var step = DataMigrationSql.Step(count, partitions);
        // What Bounds returns for keys 1..count.
        var bounds = Enumerable.Range(1, count).Where(rn => rn % step is 0 or 1 || rn == count).Select(rn => $"{rn}").ToList();

        var result = DataMigrationSql.Partitions("M", count, step, bounds);

        var ranges = result.Select(p => Enumerable.Range(1, count).Where(k => k >= Key(p.RangeStart) && k <= Key(p.RangeEnd))).ToList();
        Assert.Equal(sizes, result.Select(p => p.TotalRows));
        Assert.Equal(sizes, ranges.Select(r => (long)r.Count()));
        Assert.Equal(Enumerable.Range(1, count), ranges.SelectMany(r => r));
        Assert.All(result, p => Assert.Equal(p.RangeStart, p.Cursor));
    }

    private static int Key(string key) => int.Parse(key, CultureInfo.InvariantCulture);
}
