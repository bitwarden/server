using Bit.DataMigrations;
using Xunit;

namespace Bit.Infrastructure.IntegrationTest.DataMigrations;

public class DataMigrationSqlTests
{
    private static DataMigrationSql Sql(bool sqlServer, string[] inputs, string[] outputs) =>
        new(identifier => $"[{identifier}]", sqlServer, "T", inputs, outputs);

    [Fact]
    public void UpdateFromJson_InPlace_UpdatesFromAKeyedTableVariableTypedFromTheTable()
    {
        Assert.Equal(
            """
            SET DEADLOCK_PRIORITY LOW;
            SET NOCOUNT ON;
            DECLARE @c TABLE (k uniqueidentifier NOT NULL PRIMARY KEY, n0 varchar(30), o0 varchar(30));
            INSERT @c (k, n0, o0) SELECT k, n0, o0 FROM OPENJSON({0}) WITH (k uniqueidentifier '$.k', n0 varchar(30) '$.n0', o0 varchar(30) '$.o0');
            SET NOCOUNT OFF;
            UPDATE t SET [A] = j.n0 FROM [T] t JOIN @c j ON t.[Id] = j.k AND (CAST(t.[A] AS VARBINARY(MAX)) = CAST(j.o0 AS VARBINARY(MAX)) OR (t.[A] IS NULL AND j.o0 IS NULL));
            """,
            Sql(sqlServer: true, ["A"], ["A"]).UpdateFromJson(new Dictionary<string, string> { ["A"] = "varchar(30)" }));
    }

    [Fact]
    public void UpdateFromJson_SetsEveryOutputIfEveryInputIsUnchanged()
    {
        Assert.Equal(
            """
            SET DEADLOCK_PRIORITY LOW;
            SET NOCOUNT ON;
            DECLARE @c TABLE (k uniqueidentifier NOT NULL PRIMARY KEY, n0 nvarchar(max), n1 int, o0 varchar(max), o1 nvarchar(max));
            INSERT @c (k, n0, n1, o0, o1) SELECT k, n0, n1, o0, o1 FROM OPENJSON({0}) WITH (k uniqueidentifier '$.k', n0 nvarchar(max) '$.n0', n1 int '$.n1', o0 varchar(max) '$.o0', o1 nvarchar(max) '$.o1');
            SET NOCOUNT OFF;
            UPDATE t SET [B] = j.n0, [C] = j.n1 FROM [T] t JOIN @c j ON t.[Id] = j.k AND (CAST(t.[A] AS VARBINARY(MAX)) = CAST(j.o0 AS VARBINARY(MAX)) OR (t.[A] IS NULL AND j.o0 IS NULL)) AND (CAST(t.[B] AS VARBINARY(MAX)) = CAST(j.o1 AS VARBINARY(MAX)) OR (t.[B] IS NULL AND j.o1 IS NULL));
            """,
            Sql(sqlServer: true, ["A", "B"], ["B", "C"]).UpdateFromJson(
                new Dictionary<string, string> { ["A"] = "varchar(max)", ["B"] = "nvarchar(max)", ["C"] = "int" }));
    }

    [Fact]
    public void UpdateFromJson_InputThatIsNotText_IsComparedAsItsType()
    {
        Assert.EndsWith("AND (t.[A] = j.o0 OR (t.[A] IS NULL AND j.o0 IS NULL));",
            Sql(sqlServer: true, ["A"], ["A"]).UpdateFromJson(new Dictionary<string, string> { ["A"] = "int" }));
    }

    [Fact]
    public void Json_NamesEachOutputAndInputForUpdateFromJson()
    {
        var id = Guid.Parse("00000000-0000-0000-0000-000000000001");

        Assert.Equal("""[{"k":"00000000-0000-0000-0000-000000000001","n0":"b","n1":1,"o0":"a","o1":null}]""",
            DataMigrationSql.Json([new(id, ["b", 1], ["a", null])]));
    }

    [Theory]
    [InlineData("A", "A", "a", "b", "UPDATE [T] SET [A] = {1} WHERE [Id] = {0} AND [A] = {2}")]
    [InlineData("A", "A", null, "b", "UPDATE [T] SET [A] = {1} WHERE [Id] = {0} AND [A] IS NULL")]
    [InlineData("A", "A", "a", null, "UPDATE [T] SET [A] = NULL WHERE [Id] = {0} AND [A] = {1}")]
    [InlineData("A", "B", "a", "b", "UPDATE [T] SET [B] = {1} WHERE [Id] = {0} AND [A] = {2}")]
    [InlineData("A", "B", null, null, "UPDATE [T] SET [B] = NULL WHERE [Id] = {0} AND [A] IS NULL")]
    public void UpdateRow_WritesTheOutputIfTheInputIsUnchanged_NullsAsLiterals(string input, string output, string? value,
        string? after, string expected)
    {
        var (sql, args) = Sql(sqlServer: false, [input], [output]).UpdateRow(new(Guid.Empty, [after], [value]));

        Assert.Equal(expected, sql);
        Assert.Equal(new object?[] { Guid.Empty, after, value }.OfType<object>(), args);
    }

    [Fact]
    public void UpdateRow_SetsEveryOutputIfEveryInputIsUnchanged()
    {
        var (sql, args) = Sql(sqlServer: false, ["A", "B"], ["B", "C"]).UpdateRow(new(Guid.Empty, ["x", null], [null, "y"]));

        Assert.Equal("UPDATE [T] SET [B] = {1}, [C] = NULL WHERE [Id] = {0} AND [A] IS NULL AND [B] = {2}", sql);
        Assert.Equal([Guid.Empty, "x", "y"], args);
    }

    [Fact]
    public void Select_ReadsFromTheCursorThroughTheRangeEndPerProvider()
    {
        Assert.Equal("SELECT TOP (5) [Id], [A] FROM [T] WHERE [Id] >= {0} AND [Id] <= {1} ORDER BY [Id]",
            Sql(sqlServer: true, ["A"], ["A"]).Select(5));
        Assert.Equal("SELECT [Id], [A] FROM [T] WHERE [Id] >= {0} AND [Id] <= {1} ORDER BY [Id] LIMIT 5",
            Sql(sqlServer: false, ["A"], ["A"]).Select(5));
    }

    [Fact]
    public void FirstLastAndNextKey_ReadOneRowPerProvider()
    {
        var sqlServer = Sql(sqlServer: true, ["A"], ["A"]);
        Assert.Equal("SELECT TOP (1) [Id] AS [Value] FROM [T] ORDER BY [Id]", sqlServer.FirstKey);
        Assert.Equal("SELECT TOP (1) [Id] AS [Value] FROM [T] ORDER BY [Id] DESC", sqlServer.LastKey);
        Assert.Equal("SELECT TOP (1) [Id] AS [Value] FROM [T] WHERE [Id] > {0} ORDER BY [Id]", sqlServer.NextKey);
        Assert.Equal("SELECT [Id] AS [Value] FROM [T] ORDER BY [Id] DESC LIMIT 1", Sql(sqlServer: false, ["A"], ["A"]).LastKey);
    }

    [Fact]
    public void Select_ReadsEveryInputAndOutputOnce()
    {
        Assert.Equal("SELECT TOP (5) [Id], [A], [B], [C] FROM [T] WHERE [Id] >= {0} AND [Id] <= {1} ORDER BY [Id]",
            Sql(sqlServer: true, ["A", "B"], ["B", "C"]).Select(5));
    }
}
