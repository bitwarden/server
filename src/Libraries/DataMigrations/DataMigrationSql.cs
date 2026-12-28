using System.Text.Json;

namespace Bit.DataMigrations;

/// <param name="Outputs">The converted values, in the order of the outputs.</param>
/// <param name="Inputs">The values read, in the order of the inputs, which the write requires the row still holds.</param>
internal record DataMigrationChange(Guid Id, object?[] Outputs, object?[] Inputs);

/// <summary>One of <see cref="DataMigrationSql.HistogramSteps"/>.</summary>
internal record DataMigrationHistogramStep(Guid Key, double Rows);

/// <summary>
/// The SQL a <see cref="DataMigration{TEntity}"/> runs against its table
/// </summary>
internal class DataMigrationSql(Func<string, string> quote, bool sqlServer, string table, IReadOnlyList<string> inputs,
    IReadOnlyList<string> outputs)
{
    // OPENJSON silently truncates values to a declared length, so string and binary columns are declared (max) and the
    // UPDATE itself rejects a value too long for its column.
    internal const string ColumnType =
        """
        SELECT CASE
            WHEN CHARACTER_MAXIMUM_LENGTH IS NOT NULL THEN CASE DATA_TYPE
                WHEN 'char' THEN 'varchar' WHEN 'nchar' THEN 'nvarchar' WHEN 'binary' THEN 'varbinary' ELSE DATA_TYPE END + '(max)'
            WHEN DATA_TYPE IN ('decimal', 'numeric') THEN DATA_TYPE + '(' + CAST(NUMERIC_PRECISION AS VARCHAR(10)) + ',' + CAST(NUMERIC_SCALE AS VARCHAR(10)) + ')'
            WHEN DATA_TYPE IN ('datetime2', 'datetimeoffset', 'time') THEN DATA_TYPE + '(' + CAST(DATETIME_PRECISION AS VARCHAR(10)) + ')'
            ELSE DATA_TYPE END AS Value
        FROM INFORMATION_SCHEMA.COLUMNS
        WHERE TABLE_SCHEMA = SCHEMA_NAME() AND TABLE_NAME = {0} AND COLUMN_NAME = {1}
        """;

    /// <summary>
    /// SQL Server's own row count for a table, which reads none of it but is only approximate while others write to it.
    /// </summary>
    internal const string TableRows =
        "SELECT SUM(rows) AS Value FROM sys.partitions WHERE object_id = OBJECT_ID({0}) AND index_id IN (0, 1)";

    /// <summary>
    /// The steps of the primary key's statistics histogram on SQL Server: up to about 200 keys in order, each with the
    /// estimated rows after the previous step's key, up to and including its own. None if they were never updated.
    /// </summary>
    internal const string HistogramSteps =
        """
        SELECT CAST(h.range_high_key AS UNIQUEIDENTIFIER) AS [Key], CAST(h.range_rows + h.equal_rows AS FLOAT) AS [Rows]
        FROM sys.indexes i CROSS APPLY sys.dm_db_stats_histogram(i.object_id, i.index_id) h
        WHERE i.object_id = OBJECT_ID({0}) AND i.is_primary_key = 1 ORDER BY h.step_number
        """;

    internal IEnumerable<string> Columns => inputs.Union(outputs);

    internal string Table => field ??= quote(table);
    private string Key => field ??= quote(nameof(IDataMigrationEntity.Id));
    private List<string> Inputs => field ??= inputs.Select(quote).ToList();
    private List<string> Outputs => field ??= outputs.Select(quote).ToList();
    private string SelectList => field ??= string.Join(", ", Columns.Select(quote).Prepend(Key));

    /// <example>SELECT COUNT_BIG(*) AS [Value] FROM [T]</example>
    internal string Count => $"SELECT {(sqlServer ? "COUNT_BIG" : "COUNT")}(*) AS {quote("Value")} FROM {Table}";

    /// <example>SELECT TOP (1) [Id] AS [Value] FROM [T] ORDER BY [Id]</example>
    internal string FirstKey => OneKey($"ORDER BY {Key}");

    /// <example>SELECT TOP (1) [Id] AS [Value] FROM [T] ORDER BY [Id] DESC</example>
    internal string LastKey => OneKey($"ORDER BY {Key} DESC");

    /// <example>SELECT TOP (1) [Id] AS [Value] FROM [T] WHERE [Id] > {0} ORDER BY [Id]</example>
    internal string NextKey => OneKey($"WHERE {Key} > {{0}} ORDER BY {Key}");

    /// <summary>
    /// The key of the first and last row of every <paramref name="step"/> rows. It reads every key in order, but nothing
    /// that needs the whole table buffered, like a count of it.
    /// </summary>
    /// <example>
    /// SELECT [Id] AS [Value] FROM (SELECT [Id], ROW_NUMBER() OVER (ORDER BY [Id]) AS rn FROM [T]) x
    /// WHERE rn % 4 IN (0, 1) ORDER BY rn
    /// </example>
    internal string Bounds(long step) =>
        $"SELECT {Key} AS {quote("Value")} FROM (SELECT {Key}, ROW_NUMBER() OVER (ORDER BY {Key}) AS rn " +
        $"FROM {Table}) x WHERE rn % {step} IN (0, 1) ORDER BY rn";

    /// <example>SELECT TOP (1001) [Id], [A], [B] FROM [T] WHERE [Id] >= {0} AND [Id] &lt;= {1} ORDER BY [Id]</example>
    internal string Select(int take) => sqlServer
        ? $"SELECT TOP ({take}) {SelectList} FROM {Table} WHERE {Key} >= {{0}} AND {Key} <= {{1}} ORDER BY {Key}"
        : $"SELECT {SelectList} FROM {Table} WHERE {Key} >= {{0}} AND {Key} <= {{1}} ORDER BY {Key} LIMIT {take}";

    /// <summary>Writes the change's outputs if every input still holds the value read.</summary>
    /// <example>UPDATE [T] SET [B] = {1} WHERE [Id] = {0} AND [A] = {2}, with NULL and IS NULL for null values</example>
    internal (string Sql, object[] Args) UpdateRow(DataMigrationChange change)
    {
        var args = new List<object> { change.Id };

        var set = string.Join(", ", Outputs.Select((output, i) => $"{output} = {Param(change.Outputs[i])}"));
        var cas = string.Join(" AND ", Inputs.Select((input, i) =>
            change.Inputs[i] is null ? $"{input} IS NULL" : $"{input} = {Param(change.Inputs[i])}"));
        return ($"UPDATE {Table} SET {set} WHERE {Key} = {{0}} AND {cas}", args.ToArray());

        string Param(object? argument)
        {
            if (argument is null)
            {
                return "NULL";
            }

            args.Add(argument);
            return $"{{{args.Count - 1}}}";
        }
    }

    /// <summary>
    /// <see cref="UpdateRow"/> for a batch from <see cref="Json"/>, parsed into a keyed table variable first: joining
    /// <c>OPENJSON</c> directly leaves SQL Server unaware the keys are unique, so it sorts every row, <c>(max)</c> values
    /// included, to update each once. <paramref name="types"/> holds each column's type. Text is compared as bytes, since
    /// a collation can ignore case and always ignores trailing spaces. In a deadlock the application's writes win.
    /// </summary>
    /// <example>
    /// SET DEADLOCK_PRIORITY LOW;
    /// SET NOCOUNT ON;
    /// DECLARE @c TABLE (k uniqueidentifier NOT NULL PRIMARY KEY, n0 varchar(max), o0 varchar(max));
    /// INSERT @c (k, n0, o0) SELECT k, n0, o0 FROM OPENJSON({0}) WITH (k uniqueidentifier '$.k', n0 varchar(max) '$.n0', o0 varchar(max) '$.o0');
    /// SET NOCOUNT OFF;
    /// UPDATE t SET [B] = j.n0 FROM [T] t JOIN @c j ON t.[Id] = j.k
    ///     AND (CAST(t.[A] AS VARBINARY(MAX)) = CAST(j.o0 AS VARBINARY(MAX)) OR (t.[A] IS NULL AND j.o0 IS NULL));
    /// </example>
    internal string UpdateFromJson(IReadOnlyDictionary<string, string> types)
    {
        var columns = outputs.Select((output, i) => (Name: $"n{i}", Type: types[output]))
            .Concat(inputs.Select((input, i) => (Name: $"o{i}", Type: types[input]))).ToList();
        var names = string.Join(", ", columns.Select(c => c.Name));
        var declare = string.Join(", ", columns.Select(c => $"{c.Name} {c.Type}"));
        var with = string.Join(", ", columns.Select(c => $"{c.Name} {c.Type} '$.{c.Name}'"));
        var set = string.Join(", ", Outputs.Select((output, i) => $"{output} = j.n{i}"));
        var cas = string.Join(" AND ", Inputs.Select((input, i) =>
            $"({Exact($"t.{input}", types[inputs[i]])} = {Exact($"j.o{i}", types[inputs[i]])} OR (t.{input} IS NULL AND j.o{i} IS NULL))"));

        return $$"""
            SET DEADLOCK_PRIORITY LOW;
            SET NOCOUNT ON;
            DECLARE @c TABLE (k uniqueidentifier NOT NULL PRIMARY KEY, {{declare}});
            INSERT @c (k, {{names}}) SELECT k, {{names}} FROM OPENJSON({0}) WITH (k uniqueidentifier '$.k', {{with}});
            SET NOCOUNT OFF;
            UPDATE t SET {{set}} FROM {{Table}} t JOIN @c j ON t.{{Key}} = j.k AND {{cas}};
            """;

        static string Exact(string value, string type) =>
            type.Contains("char", StringComparison.OrdinalIgnoreCase) ? $"CAST({value} AS VARBINARY(MAX))" : value;
    }

    /// <summary>The batch <see cref="UpdateFromJson"/> reads: each change's key, outputs and inputs.</summary>
    /// <example>[{"k":"…","n0":"B","o0":"b"}]</example>
    internal static string Json(IEnumerable<DataMigrationChange> changes) =>
        JsonSerializer.Serialize(changes.Select(change => new Dictionary<string, object?> { ["k"] = change.Id }
            .Concat(change.Outputs.Select((value, i) => KeyValuePair.Create($"n{i}", value)))
            .Concat(change.Inputs.Select((value, i) => KeyValuePair.Create($"o{i}", value)))
            .ToDictionary()));

    private string OneKey(string clauses) => sqlServer
        ? $"SELECT TOP (1) {Key} AS {quote("Value")} FROM {Table} {clauses}"
        : $"SELECT {Key} AS {quote("Value")} FROM {Table} {clauses} LIMIT 1";
}
