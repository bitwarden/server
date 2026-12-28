using System.Linq.Expressions;
using Bit.DataMigrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Bit.Infrastructure.IntegrationTest.DataMigrations;

public record ScratchRow(Guid Id, string? Value) : IDataMigrationEntity;

public record ScratchCopyRow(Guid Id, string? Value, string? Copy) : IDataMigrationEntity;

public record ScratchBytesRow(Guid Id, byte[]? Bytes) : IDataMigrationEntity;

/// <summary>
/// A throwaway table for one test, with a <c>Value</c> column that rejects <c>'boom'</c> so writes can be made to fail,
/// an empty <c>Copy</c> column of the same type to convert into, and an empty binary <c>Bytes</c> column. Dropped, along
/// with its migration's state, on dispose.
/// </summary>
public sealed class ScratchTable(IServiceProvider services) : IAsyncDisposable
{
    public string Name { get; } = $"DmTest_{Guid.NewGuid():N}";

    public static async Task<ScratchTable> CreateAsync(IServiceProvider services, IEnumerable<string?> values)
    {
        var table = new ScratchTable(services);
        await table.ExecuteAsync((db, q) =>
        {
            var (idType, bytesType) = db.Database.ProviderName switch
            {
                "Microsoft.EntityFrameworkCore.SqlServer" => ("UNIQUEIDENTIFIER", "VARBINARY(50)"),
                "Npgsql.EntityFrameworkCore.PostgreSQL" => ("UUID", "BYTEA"),
                "Pomelo.EntityFrameworkCore.MySql" => ("CHAR(36)", "VARBINARY(50)"),
                _ => ("TEXT", "BLOB"),
            };
            return ($"CREATE TABLE {q(table.Name)} ({q("Id")} {idType} NOT NULL PRIMARY KEY, " +
                    $"{q("Value")} VARCHAR(50) NULL CHECK ({q("Value")} <> 'boom'), {q("Copy")} VARCHAR(50) NULL, " +
                    $"{q("Bytes")} {bytesType} NULL)", []);
        });
        await table.InsertAsync(values);
        return table;
    }

    public async Task InsertAsync(IEnumerable<string?> values)
    {
        var rows = values.Select(v => new ScratchRow(Guid.NewGuid(), v)).ToList();
        if (rows.Count > 0)
        {
            await ExecuteAsync((_, q) => (
                $"INSERT INTO {q(Name)} ({q("Id")}, {q("Value")}) VALUES " +
                string.Join(", ", rows.Select((r, i) => r.Value is null ? $"({{{i}}}, NULL)" : $"({{{i}}}, '{r.Value}')")),
                rows.Select(r => (object)r.Id).ToArray()));
        }
    }

    public Task<List<ScratchRow>> ReadAllAsync() => ReadAsync<ScratchRow>("Value");

    public Task<List<ScratchCopyRow>> ReadCopiesAsync() => ReadAsync<ScratchCopyRow>("Value", "Copy");

    public Task<List<ScratchBytesRow>> ReadBytesAsync() => ReadAsync<ScratchBytesRow>("Bytes");

    public Task UpdateAsync(Guid id, string value, string column = "Value") =>
        ExecuteAsync((_, q) => ($"UPDATE {q(Name)} SET {q(column)} = '{value}' WHERE {q("Id")} = {{0}}", [id]));

    public Task SetBytesAsync(Guid id, byte[] bytes) =>
        ExecuteAsync((_, q) => ($"UPDATE {q(Name)} SET {q("Bytes")} = {{1}} WHERE {q("Id")} = {{0}}", [id, bytes]));

    /// <summary>Fills the statistics SQL Server otherwise leaves empty on a table this new.</summary>
    public Task UpdateStatisticsAsync() =>
        ExecuteAsync((_, q) => ($"UPDATE STATISTICS {q(Name)} WITH FULLSCAN", []));

    /// <summary>
    /// Makes only the first update of the table fail, on SQL Server. Counted by a sequence, which a failure doesn't roll back.
    /// </summary>
    public async Task FailFirstUpdateAsync()
    {
        await ExecuteAsync((_, q) => ($"CREATE SEQUENCE {q($"{Name}_Updates")} START WITH 1", []));
        await ExecuteAsync((_, q) => (
            $"CREATE TRIGGER {q($"{Name}_Fail")} ON {q(Name)} AFTER UPDATE AS BEGIN SET NOCOUNT ON; " +
            $"DECLARE @n INT = NEXT VALUE FOR {q($"{Name}_Updates")}; IF @n = 1 THROW 50000, 'first', 1; END", []));
    }

    public Task DropUpdateSequenceAsync() => ExecuteAsync((_, q) => ($"DROP SEQUENCE {q($"{Name}_Updates")}", []));

    public Task DeleteAsync(Guid id) =>
        ExecuteAsync((_, q) => ($"DELETE FROM {q(Name)} WHERE {q("Id")} = {{0}}", [id]));

    public async ValueTask DisposeAsync()
    {
        await ExecuteAsync((_, q) => ($"DROP TABLE {q(Name)}", []));
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<DbContext>().Set<DataMigrationState>()
            .Where(s => s.Name == Name).ExecuteDeleteAsync();
    }

    private async Task<List<T>> ReadAsync<T>(params string[] columns)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DbContext>();
        Func<string, string> q = db.GetService<ISqlGenerationHelper>().DelimitIdentifier;
        var sql = $"SELECT {string.Join(", ", columns.Prepend("Id").Select(q))} FROM {q(Name)}";
        return await db.Database.SqlQueryRaw<T>(sql).ToListAsync();
    }

    private async Task ExecuteAsync(Func<DbContext, Func<string, string>, (string Sql, object[] Args)> build)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DbContext>();
        var (sql, args) = build(db, db.GetService<ISqlGenerationHelper>().DelimitIdentifier);
        await db.Database.ExecuteSqlRawAsync(sql, args);
    }
}

/// <summary>
/// Uppercases <see cref="ScratchRow.Value"/> in place, swapping <c>null</c> and <c>"to-null"</c> for <c>"was-null"</c>
/// and <c>null</c>; <c>"throw"</c> fails to transform, and <c>"cas-throw"</c> and <c>"too-long"</c> fail to write.
/// </summary>
public class SampleMigration(ScratchTable table, int batchSize = 3, int partitionCount = 1, int maxParallelBatches = 1)
    : DataMigration<ScratchRow>
{
    public override string Name => table.Name;
    public override string Table => TableName ?? table.Name;
    public string? TableName { get; set; }
    public override Expression<Func<ScratchRow, object?>> Inputs => r => r.Value;
    public override Expression<Func<ScratchRow, object?>> Outputs => r => r.Value;
    public override int BatchSize => batchSize;
    public override int PartitionCount => partitionCount;
    public override int MaxParallelBatches => maxParallelBatches;
    public Action<string?>? OnTransform { get; init; }

    public override ValueTask<ScratchRow> TransformAsync(ScratchRow entity, CancellationToken cancellationToken)
    {
        OnTransform?.Invoke(entity.Value);
        return ValueTask.FromResult(entity with { Value = Convert(entity.Value) });
    }

    public static string? Convert(string? value) => value switch
    {
        "throw" => throw new InvalidOperationException(),
        "cas-throw" => "boom",
        "too-long" => new string('X', 51),
        "to-null" => null,
        null => "was-null",
        _ => value.ToUpperInvariant(),
    };
}

/// <summary>Converts <see cref="ScratchCopyRow"/> with the given inputs, outputs and transform, three rows per batch.</summary>
public class ScratchCopyMigration(string table, Expression<Func<ScratchCopyRow, object?>> inputs,
    Expression<Func<ScratchCopyRow, object?>> outputs, Func<ScratchCopyRow, ScratchCopyRow> transform)
    : DataMigration<ScratchCopyRow>
{
    public override string Name => table;
    public override string Table => table;
    public override Expression<Func<ScratchCopyRow, object?>> Inputs => inputs;
    public override Expression<Func<ScratchCopyRow, object?>> Outputs => outputs;
    public override int BatchSize => 3;

    public override ValueTask<ScratchCopyRow> TransformAsync(ScratchCopyRow entity, CancellationToken cancellationToken) =>
        ValueTask.FromResult(transform(entity));

    /// <summary>Converts <c>Value</c> into <c>Copy</c> like <see cref="SampleMigration"/>.</summary>
    public static ScratchCopyMigration Copies(ScratchTable table, Action<string?>? onTransform = null) =>
        new(table.Name, r => r.Value, r => r.Copy, r =>
        {
            onTransform?.Invoke(r.Value);
            return r with { Copy = SampleMigration.Convert(r.Value) };
        });
}

/// <summary>
/// Sets the high bit of every byte of <see cref="ScratchBytesRow.Bytes"/>, returning a new array each time, so a value
/// already converted converts to an equal but distinct array.
/// </summary>
public class BinaryMigration(ScratchTable table) : DataMigration<ScratchBytesRow>
{
    public override string Name => table.Name;
    public override string Table => table.Name;
    public override Expression<Func<ScratchBytesRow, object?>> Inputs => r => r.Bytes;
    public override Expression<Func<ScratchBytesRow, object?>> Outputs => r => r.Bytes;
    public override int BatchSize => 3;

    public override ValueTask<ScratchBytesRow> TransformAsync(ScratchBytesRow entity, CancellationToken cancellationToken) =>
        ValueTask.FromResult(entity with { Bytes = entity.Bytes?.Select(b => (byte)(b | 0x80)).ToArray() });
}
