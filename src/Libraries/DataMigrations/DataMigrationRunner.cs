using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Bit.DataMigrations;

/// <param name="Owner">Identifies the run's leases; a run takes back leases its owner already holds.</param>
/// <param name="Scheduled">Skip paused partitions, and stop one that's paused mid-run. Other runs ignore pauses.</param>
/// <param name="MaxBatches">The most batches to run per partition.</param>
/// <param name="DryRun">Read and transform from each partition's cursor without leasing or writing anything.</param>
public record DataMigrationRunOptions(string Owner, bool Scheduled = false, int? MaxBatches = null, bool DryRun = false);

public enum PartitionRunStatus
{
    Completed,
    BatchLimit,
    Stopped,
    Error,
}

/// <param name="FailedKeys">The keys of the first 100 failed rows.</param>
public record PartitionRunResult(int Partition, PartitionRunStatus Status, long Scanned, long Converted, long Skipped,
    long Failed, IReadOnlyList<string> FailedKeys, IReadOnlyList<TimeSpan> BatchDurations);

internal record DataMigrationFailure(string Key, string Error);

/// <param name="Cursor">The key of the next batch's first row, or the same cursor once <paramref name="Done"/>.</param>
internal record DataMigrationBatch(string Cursor, int Scanned, int Converted, int Skipped,
    IReadOnlyList<DataMigrationFailure> Failures, bool Done);

public interface IDataMigrationRunner
{
    IEnumerable<string> Names { get; }

    /// <summary>Splits a migration into paused partitions, unless it already has them.</summary>
    Task EnsurePartitionsAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>
    /// Discards a migration's partitions and progress, and splits it again into paused partitions from the table as it
    /// is now, so rows written since the last split are covered.
    /// </summary>
    Task ResetAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>Runs a migration's incomplete partitions.</summary>
    Task<IReadOnlyList<PartitionRunResult>> RunAsync(
        string name,
        DataMigrationRunOptions options,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs a migration until every partition completes, ignoring pauses and first resetting partitions that completed
    /// with failed rows. Returns whether it completed without failed rows.
    /// </summary>
    Task<bool> RunToCompletionAsync(string name, CancellationToken cancellationToken = default);
}

internal class DataMigrationRunner(IEnumerable<DataMigration> migrations, IServiceScopeFactory scopeFactory,
    DataMigrationStateRepository repository, DataMigrationMetrics metrics, TimeProvider timeProvider,
    ILogger<DataMigrationRunner> logger) : IDataMigrationRunner
{
    private readonly Dictionary<string, DataMigration> _migrations = migrations.ToDictionary(m => m.Name);

    // Built here so a mistake in a migration's inputs or outputs fails at startup rather than mid-run.
    private readonly Dictionary<string, Columns> _columns =
        migrations.ToDictionary(m => m.Name, m => (Columns)Typed(nameof(ColumnsOf), m, null, [m])!);

    private readonly ConcurrentDictionary<string, string> _sqlServerUpdates = new();

    internal TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(5);
    internal TimeSpan ErrorDelay { get; set; } = TimeSpan.FromSeconds(20);

    public IEnumerable<string> Names => _migrations.Keys;

    public async Task EnsurePartitionsAsync(string name, CancellationToken cancellationToken = default)
    {
        if ((await repository.GetManyAsync(name, cancellationToken)).Count > 0)
        {
            return;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var partitions = await SplitAsync(_migrations[name], scope.ServiceProvider.GetRequiredService<DbContext>(), cancellationToken);
        var now = timeProvider.GetUtcNow().UtcDateTime;
        partitions.ForEach(p => p.PausedDate = now);
        await repository.CreateManyAsync(partitions, cancellationToken);
    }

    public async Task ResetAsync(string name, CancellationToken cancellationToken = default)
    {
        await repository.DeleteManyAsync(name, cancellationToken);
        await EnsurePartitionsAsync(name, cancellationToken);
    }

    public async Task<IReadOnlyList<PartitionRunResult>> RunAsync(string name, DataMigrationRunOptions options,
        CancellationToken cancellationToken = default)
    {
        var migration = _migrations[name];
        var partitions = (await repository.GetManyAsync(name, cancellationToken)).Where(p => p.CompletedDate == null);
        var results = new ConcurrentBag<PartitionRunResult>();

        await Parallel.ForEachAsync(partitions,
            new ParallelOptions { MaxDegreeOfParallelism = migration.MaxParallelBatches, CancellationToken = cancellationToken },
            async (partition, ct) => results.Add(await RunPartitionAsync(migration, partition, options, ct)));

        return results.OrderBy(r => r.Partition).ToList();
    }

    public async Task<bool> RunToCompletionAsync(string name, CancellationToken cancellationToken = default)
    {
        await EnsurePartitionsAsync(name, cancellationToken);
        await repository.ResetFailedAsync(name, cancellationToken);

        for (var errors = 0; ;)
        {
            var results = await RunAsync(name, new(Environment.MachineName), cancellationToken);
            var states = await repository.GetManyAsync(name, cancellationToken);
            if (states.All(s => s.CompletedDate != null))
            {
                return states.Sum(s => s.RowsFailed) == 0;
            }

            var error = results.Any(r => r.Status == PartitionRunStatus.Error);
            if (error && ++errors == 3)
            {
                return false;
            }

            await Task.Delay(error ? ErrorDelay : RetryDelay, timeProvider, cancellationToken);
        }
    }

    private async Task<PartitionRunResult> RunPartitionAsync(DataMigration migration, DataMigrationState partition,
        DataMigrationRunOptions options, CancellationToken cancellationToken)
    {
        long scanned = 0, converted = 0, skipped = 0, failed = 0;
        var failedKeys = new List<string>();
        var durations = new List<TimeSpan>();
        PartitionRunResult Result(PartitionRunStatus status) =>
            new(partition.Partition, status, scanned, converted, skipped, failed, failedKeys, durations);

        var state = options.DryRun
            ? partition
            : await repository.AcquireLeaseAsync(partition.Id, options.Owner, migration.LeaseDuration,
                respectPause: options.Scheduled, cancellationToken);

        if (state is null)
        {
            logger.LogInformation(
                "Data migration {Name} partition {Partition} didn't start: paused {PausedDate}, leased by {LeaseOwner} until {LeaseExpiresDate}",
                migration.Name, partition.Partition, partition.PausedDate, partition.LeaseOwner, partition.LeaseExpiresDate);
            return Result(PartitionRunStatus.Stopped);
        }

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<DbContext>();
            var cursor = state.Cursor;

            for (var batches = 0; batches < (options.MaxBatches ?? int.MaxValue); batches++)
            {
                var start = timeProvider.GetTimestamp();
                var batch = await (Task<DataMigrationBatch>)Typed(nameof(RunBatchAsync), migration, this,
                    [migration, db, cursor, state.RangeEnd, options.DryRun, cancellationToken])!;

                cursor = batch.Cursor;
                scanned += batch.Scanned;
                converted += batch.Converted;
                skipped += batch.Skipped;
                failed += batch.Failures.Count;

                foreach (var failure in batch.Failures)
                {
                    logger.LogWarning("Data migration {Name} failed to convert row {Key}: {Error}", migration.Name,
                        failure.Key, failure.Error);
                    if (failedKeys.Count < 100)
                    {
                        failedKeys.Add(failure.Key);
                    }
                }

                var checkpoint = new DataMigrationCheckpoint(cursor, batch.Scanned, batch.Converted, batch.Skipped,
                    batch.Failures.Count, batch.Done);

                if (!options.DryRun && !await repository.CheckpointAsync(state.Id, options.Owner, checkpoint,
                        migration.LeaseDuration, respectPause: options.Scheduled, cancellationToken))
                {
                    logger.LogInformation(
                        "Data migration {Name} partition {Partition} stopped at batch {Batch}: paused, reset or leased by another owner",
                        migration.Name, partition.Partition, batches + 1);

                    return Result(PartitionRunStatus.Stopped);
                }

                durations.Add(timeProvider.GetElapsedTime(start));
                metrics.RecordBatch(migration.Name, partition.Partition, options.DryRun, batch,
                    batch.Done ? 0 : state.TotalRows - state.RowsScanned - scanned, durations[^1]);

                if (batch.Done)
                {
                    return Result(PartitionRunStatus.Completed);
                }
            }

            return Result(PartitionRunStatus.BatchLimit);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Data migration {Name} partition {Partition} failed", migration.Name, partition.Partition);
            return Result(PartitionRunStatus.Error);
        }
        finally
        {
            if (!options.DryRun)
            {
                await repository.ReleaseLeaseAsync(state.Id, options.Owner, CancellationToken.None);
            }
        }
    }

    private async Task<List<DataMigrationState>> SplitAsync(DataMigration migration, DbContext db,
        CancellationToken cancellationToken)
    {
        var sql = Sql(db, migration);
        var count = await db.Database.SqlQueryRaw<long>(sql.Count).SingleAsync(cancellationToken);
        if (count == 0)
        {
            return [];
        }

        var step = Step(count, migration.PartitionCount);
        var bounds = await db.Database.SqlQueryRaw<Guid>(sql.Bounds(step)).ToListAsync(cancellationToken);
        return Partitions(migration.Name, count, step, bounds.Select(b => b.ToString()).ToList());
    }

    /// <summary>
    /// Rows per partition. <see cref="DataMigrationSql.Bounds"/> returns each partition's first and last row in pairs,
    /// so it's at least two.
    /// </summary>
    internal static long Step(long count, int partitionCount) => Math.Max(2, (count + partitionCount - 1) / partitionCount);

    /// <summary>
    /// Partitions from the keys <see cref="DataMigrationSql.Bounds"/> returns; the last partition's pair is one key if it
    /// has one row.
    /// </summary>
    internal static List<DataMigrationState> Partitions(string name, long count, long step, IReadOnlyList<string> bounds) =>
        bounds.Chunk(2).Select((range, i) => new DataMigrationState
        {
            Name = name,
            Partition = i,
            RangeStart = range[0],
            RangeEnd = range[^1],
            Cursor = range[0],
            TotalRows = i == (bounds.Count - 1) / 2 ? count - step * i : step,
        }).ToList();

    /// <summary>Runs the batch of rows from <paramref name="cursor"/> through <paramref name="rangeEnd"/>, inclusive.</summary>
    private async Task<DataMigrationBatch> RunBatchAsync<TEntity>(DataMigration<TEntity> migration, DbContext db,
        string cursor, string rangeEnd, bool dryRun, CancellationToken cancellationToken) where TEntity : IDataMigrationEntity
    {
        var columns = _columns[migration.Name];

        // One row past the batch, whose key is the next batch's cursor.
        var read = await db.Database.SqlQueryRaw<TEntity>(Sql(db, migration).Select(migration.BatchSize + 1),
            Guid.Parse(cursor), Guid.Parse(rangeEnd)).ToListAsync(cancellationToken);
        var rows = read.Take(migration.BatchSize).ToList();

        var changes = new List<DataMigrationChange>();
        var failures = new List<DataMigrationFailure>();
        foreach (var before in rows)
        {
            try
            {
                var after = await migration.TransformAsync(before, cancellationToken);
                if (Changed(columns.NonOutputs, before, after))
                {
                    failures.Add(new(before.Id.ToString(), "NonOutputChanged"));
                }
                else if (Changed(columns.Outputs, before, after))
                {
                    changes.Add(new(before.Id, Values(columns.Outputs, after), Values(columns.Inputs, before)));
                }
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                failures.Add(new(before.Id.ToString(), ex.GetType().Name));
            }
        }

        var written = changes.Count;
        if (!dryRun && changes.Count > 0)
        {
            (written, var writeFailures) = await WriteAsync(db, migration, changes, cancellationToken);
            failures.AddRange(writeFailures);
        }

        var done = read.Count <= migration.BatchSize;
        return new(done ? cursor : read[^1].Id.ToString(), rows.Count, written, rows.Count - written - failures.Count,
            failures, done);
    }

    private async Task<(int Written, List<DataMigrationFailure> Failures)> WriteAsync(DbContext db,
        DataMigration migration, List<DataMigrationChange> changes, CancellationToken cancellationToken)
    {
        var sqlServer = IsSqlServer(db);
        if (sqlServer && changes.Count > 1)
        {
            try
            {
                return (await WriteSqlServerAsync(db, migration, changes, cancellationToken), []);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("Data migration {Name} failed to write a batch ({Error}); writing it row by row",
                    migration.Name, ex.GetType().Name);
            }
        }

        var written = 0;
        var failures = new List<DataMigrationFailure>();
        foreach (var change in changes)
        {
            try
            {
                written += sqlServer
                    ? await WriteSqlServerAsync(db, migration, [change], cancellationToken)
                    : await WriteRowAsync(db, migration, change, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failures.Add(new(change.Id.ToString(), ex.GetType().Name));
            }
        }

        return (written, failures);
    }

    private async Task<int> WriteSqlServerAsync(DbContext db, DataMigration migration, List<DataMigrationChange> changes,
        CancellationToken cancellationToken)
    {
        if (!_sqlServerUpdates.TryGetValue(migration.Name, out var update))
        {
            var sql = Sql(db, migration);
            var types = new Dictionary<string, string>();
            foreach (var column in sql.Columns)
            {
                types[column] = await db.Database.SqlQueryRaw<string>(DataMigrationSql.ColumnType, migration.Table, column)
                    .SingleAsync(cancellationToken);
            }

            update = _sqlServerUpdates.GetOrAdd(migration.Name, sql.UpdateFromJson(types));
            logger.LogInformation("Data migration {Name} writes batches with: {Sql}", migration.Name, update);
        }

        return await db.Database.ExecuteSqlRawAsync(update, [DataMigrationSql.Json(changes)], cancellationToken);
    }

    private Task<int> WriteRowAsync(DbContext db, DataMigration migration, DataMigrationChange change,
        CancellationToken cancellationToken)
    {
        var (sql, args) = Sql(db, migration).UpdateRow(change);
        return db.Database.ExecuteSqlRawAsync(sql, args, cancellationToken);
    }

    private DataMigrationSql Sql(DbContext db, DataMigration migration) =>
        new(db.GetService<ISqlGenerationHelper>().DelimitIdentifier, IsSqlServer(db), migration.Table,
            _columns[migration.Name].Inputs.Select(p => p.Name).ToList(),
            _columns[migration.Name].Outputs.Select(p => p.Name).ToList());

    /// <summary>
    /// The properties a migration selects as <see cref="DataMigration{TEntity}.Inputs"/> and
    /// <see cref="DataMigration{TEntity}.Outputs"/>, and every other, which its transform mustn't change.
    /// </summary>
    internal static Columns ColumnsOf<TEntity>(DataMigration<TEntity> migration) where TEntity : IDataMigrationEntity
    {
        var all = typeof(TEntity).GetProperties(BindingFlags.Public | BindingFlags.Instance);
        var inputs = Selected(migration.Inputs);
        var outputs = Selected(migration.Outputs);
        var unused = all.Select(p => p.Name).Except([nameof(IDataMigrationEntity.Id), .. inputs, .. outputs]).ToList();
        if (unused.Count > 0)
        {
            throw new InvalidOperationException(
                $"Data migration {migration.Name} reads {string.Join(", ", unused)} but neither inputs nor outputs it.");
        }

        return new(Of(inputs), Of(outputs), all.Where(p => !outputs.Contains(p.Name)).ToArray());

        PropertyInfo[] Of(List<string> names) => names.Select(name => all.Single(p => p.Name == name)).ToArray();

        List<string> Selected(Expression<Func<TEntity, object?>> selector)
        {
            var body = selector.Body is UnaryExpression { NodeType: ExpressionType.Convert } convert
                ? convert.Operand
                : selector.Body;
            IEnumerable<Expression> members = body is NewExpression create ? create.Arguments : [body];
            var names = members.Select(member =>
                    member is MemberExpression { Member: PropertyInfo property } access && access.Expression == selector.Parameters[0]
                        ? property.Name
                        : throw new InvalidOperationException(
                            $"Data migration {migration.Name} must select properties, like t => t.Foo or t => new {{ t.Foo, t.Bar }}, not {selector}."))
                .Distinct().ToList();

            if (names.Count == 0 || names.Contains(nameof(IDataMigrationEntity.Id)))
            {
                throw new InvalidOperationException(
                    $"Data migration {migration.Name} must select at least one property besides Id, which is always read, not {selector}.");
            }

            return names;
        }
    }

    // Migrations are registered untyped, so the generic methods above are called typed by each one's entity. Every
    // migration derives from DataMigration<TEntity>; its private protected constructor sees to that.
    private static object? Typed(string method, DataMigration migration, object? target, object?[] args)
    {
        var type = migration.GetType();
        while (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(DataMigration<>))
        {
            type = type.BaseType!;
        }

        return typeof(DataMigrationRunner)
            .GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)!
            .MakeGenericMethod(type.GetGenericArguments()[0])
            .Invoke(target, BindingFlags.DoNotWrapExceptions, null, args, null);
    }

    private static object?[] Values(PropertyInfo[] properties, object entity) =>
        properties.Select(p => p.GetValue(entity)).ToArray();

    private static bool Changed(PropertyInfo[] properties, object before, object after) =>
        properties.Any(p => !Same(p.GetValue(before), p.GetValue(after)));

    // Arrays compare by reference, so without this a binary value would always look changed and be rewritten.
    private static bool Same(object? a, object? b) =>
        a is byte[] x && b is byte[] y ? x.AsSpan().SequenceEqual(y) : Equals(a, b);

    private static bool IsSqlServer(DbContext db) => db.Database.ProviderName == "Microsoft.EntityFrameworkCore.SqlServer";

    internal record Columns(PropertyInfo[] Inputs, PropertyInfo[] Outputs, PropertyInfo[] NonOutputs);
}
