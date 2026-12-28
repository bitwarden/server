using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Bit.DataMigrations;

/// <param name="Scheduled">
/// Skip paused partitions, and stop one that's paused mid-run. After each batch, wait as long as it took, up to a minute,
/// to leave the database room for other work. Other runs ignore pauses and don't wait.
/// </param>
/// <param name="MaxBatches">The most batches to run per partition.</param>
/// <param name="DryRun">Read and transform from each partition's cursor without leasing or writing anything.</param>
public record DataMigrationRunOptions(bool Scheduled = false, int? MaxBatches = null, bool DryRun = false);

public enum PartitionRunStatus
{
    Completed,
    BatchLimit,
    Stopped,
    Error,
}

/// <param name="Skipped">Rows left alone because another writer changed an input after it was read.</param>
/// <param name="Unchanged">Rows whose transform changed nothing.</param>
/// <param name="FailedKeys">The keys of the first 100 failed rows.</param>
public record PartitionRunResult(int Partition, PartitionRunStatus Status, long Scanned, long Converted, long Skipped,
    long Unchanged, long Failed, IReadOnlyList<string> FailedKeys, IReadOnlyList<TimeSpan> BatchDurations);

internal record DataMigrationFailure(string Key, string Error);

/// <param name="Cursor">The key of the next batch's first row, or the same cursor once <paramref name="Done"/>.</param>
internal record DataMigrationBatch(string Cursor, int Scanned, int Converted, int Skipped, int Unchanged,
    IReadOnlyList<DataMigrationFailure> Failures, bool Done);

public interface IDataMigrationRunner
{
    IEnumerable<string> Names { get; }

    /// <summary>Splits a migration into paused partitions, unless it already has them.</summary>
    Task EnsurePartitionsAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>
    /// Discards a migration's partitions and progress, and splits it again into paused partitions from the table as it
    /// is now, so rows written since the last split are covered. If the split fails, it keeps the partitions it had.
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
    // Validated here so a mistake in a migration fails at startup rather than mid-run.
    private readonly Dictionary<string, DataMigration> _migrations = migrations.ToDictionary(m => m.Name, m => m.Validate());

    private readonly ConcurrentDictionary<string, string> _sqlServerUpdates = new();

    // Splitting a large table takes longer than the 30 second default, which batches keep.
    private static readonly TimeSpan _splitTimeout = TimeSpan.FromMinutes(10);
    private static readonly MethodInfo _runBatch =
        typeof(DataMigrationRunner).GetMethod(nameof(RunBatchAsync), BindingFlags.NonPublic | BindingFlags.Instance)!;

    /// <summary>The longest a scheduled run waits between batches.</summary>
    internal static readonly TimeSpan MaxPacing = TimeSpan.FromMinutes(1);

    /// <summary>
    /// The rows above which SQL Server splits a table by its statistics rather than by reading every key, which takes
    /// hours on the largest. Those partitions are less even. Statistics from a full scan, like an index rebuild's, can have
    /// only a few steps when keys are evenly spread, and then every key is read after all.
    /// </summary>
    internal long HistogramThreshold { get; set; } = 1_000_000;

    internal TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(5);
    internal TimeSpan ErrorDelay { get; set; } = TimeSpan.FromSeconds(20);

    public IEnumerable<string> Names => _migrations.Keys;

    public async Task EnsurePartitionsAsync(string name, CancellationToken cancellationToken = default)
    {
        if ((await repository.GetManyAsync(name, cancellationToken)).Count > 0)
        {
            return;
        }

        await repository.CreateManyAsync(await SplitAsync(_migrations[name], cancellationToken), cancellationToken);
    }

    public async Task ResetAsync(string name, CancellationToken cancellationToken = default) =>
        await repository.ReplaceManyAsync(name, await SplitAsync(_migrations[name], cancellationToken), cancellationToken);

    public async Task<IReadOnlyList<PartitionRunResult>> RunAsync(string name, DataMigrationRunOptions options,
        CancellationToken cancellationToken = default)
    {
        var migration = _migrations[name];
        var partitions = (await repository.GetManyAsync(name, cancellationToken)).Where(p => p.CompletedDate == null);
        var results = new ConcurrentBag<PartitionRunResult>();
        var owner = $"{Environment.MachineName}:{Guid.NewGuid():N}";

        await Parallel.ForEachAsync(partitions,
            new ParallelOptions { MaxDegreeOfParallelism = migration.MaxParallelBatches, CancellationToken = cancellationToken },
            async (partition, ct) => results.Add(await RunPartitionAsync(migration, partition, owner, options, ct)));

        return results.OrderBy(r => r.Partition).ToList();
    }

    public async Task<bool> RunToCompletionAsync(string name, CancellationToken cancellationToken = default)
    {
        await EnsurePartitionsAsync(name, cancellationToken);
        await repository.ResetFailedAsync(name, cancellationToken);

        for (var errors = 0; ;)
        {
            var results = await RunAsync(name, new(), cancellationToken);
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
        string owner, DataMigrationRunOptions options, CancellationToken cancellationToken)
    {
        var checkpoints = new List<DataMigrationCheckpoint>();
        var failedKeys = new List<string>();
        var durations = new List<TimeSpan>();

        var state = options.DryRun
            ? partition
            : await repository.AcquireLeaseAsync(partition.Id, owner, migration.LeaseDuration,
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
            var pending = state.TotalRows - state.RowsScanned;

            for (var batches = 0; batches < (options.MaxBatches ?? int.MaxValue); batches++)
            {
                if (options.Scheduled && batches > 0)
                {
                    await Task.Delay(durations[^1] < MaxPacing ? durations[^1] : MaxPacing, timeProvider, cancellationToken);
                }

                var start = timeProvider.GetTimestamp();
                // Migrations are registered untyped, so this is called typed by each one's entity.
                var batch = await (Task<DataMigrationBatch?>)_runBatch.MakeGenericMethod(migration.EntityType).Invoke(this,
                    BindingFlags.DoNotWrapExceptions, null,
                    [migration, db, cursor, state.RangeEnd, options.DryRun ? null : (Func<Task<bool>>)RenewAsync, cancellationToken], null)!;

                if (batch is null)
                {
                    return StoppedAt(batches + 1);
                }

                foreach (var failure in batch.Failures)
                {
                    logger.LogWarning("Data migration {Name} failed to convert row {Key}: {Error}", migration.Name,
                        failure.Key, failure.Error);
                }

                cursor = batch.Cursor;
                pending -= batch.Scanned;
                failedKeys.AddRange(batch.Failures.Take(100 - failedKeys.Count).Select(f => f.Key));
                checkpoints.Add(new(cursor, batch.Scanned, batch.Converted, batch.Skipped, batch.Failures.Count, batch.Done));

                if (!options.DryRun && !await repository.CheckpointAsync(state.Id, owner, checkpoints[^1],
                        migration.LeaseDuration, respectPause: options.Scheduled, cancellationToken))
                {
                    return StoppedAt(batches + 1);
                }

                durations.Add(timeProvider.GetElapsedTime(start));
                metrics.RecordBatch(migration.Name, partition.Partition, options.DryRun, batch,
                    batch.Done ? 0 : pending, durations[^1]);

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
                await repository.ReleaseLeaseAsync(state.Id, owner, CancellationToken.None);
            }
        }

        PartitionRunResult Result(PartitionRunStatus status)
        {
            var (scanned, converted) = (checkpoints.Sum(c => c.Scanned), checkpoints.Sum(c => c.Converted));
            var (skipped, failed) = (checkpoints.Sum(c => c.Skipped), checkpoints.Sum(c => c.Failed));
            return new(partition.Partition, status, scanned, converted, skipped, scanned - converted - skipped - failed,
                failed, failedKeys, durations);
        }

        PartitionRunResult StoppedAt(int batch)
        {
            logger.LogInformation(
                "Data migration {Name} partition {Partition} stopped at batch {Batch}: paused, reset or leased by another owner",
                migration.Name, partition.Partition, batch);
            return Result(PartitionRunStatus.Stopped);
        }

        Task<bool> RenewAsync() => repository.RenewLeaseAsync(state.Id, owner, migration.LeaseDuration,
            respectPause: options.Scheduled, cancellationToken);
    }

    /// <summary>
    /// Splits the table into paused partitions of about the same number of rows, which cover every row it holds now.
    /// Later rows are written converted, so they needn't be covered.
    /// </summary>
    private async Task<List<DataMigrationState>> SplitAsync(DataMigration migration, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DbContext>();
        db.Database.SetCommandTimeout(_splitTimeout);
        var sql = Sql(db, migration);

        if (await KeysAsync(sql.FirstKey) is not [var first])
        {
            return [];
        }

        var count = IsSqlServer(db)
            ? await OrElseAsync("row count from sys.partitions", () => CountAsync(DataMigrationSql.TableRows, sql.Table), () => CountAsync(sql.Count))
            : await CountAsync(sql.Count);

        var ranges = migration.PartitionCount == 1 ? [new(first, first, count)]
            : IsSqlServer(db) && count > HistogramThreshold ? await OrElseAsync("split by statistics histogram", ByHistogramAsync, ByScanAsync)
            : await ByScanAsync();

        // The last partition runs through the table's last key and takes the rows left over, so an estimate that's off
        // changes only how even the partitions are.
        ranges[^1] = new(ranges[^1].Start, (await KeysAsync(sql.LastKey)).Single(),
            Math.Max(0, count - ranges.SkipLast(1).Sum(r => r.Rows)));

        var now = timeProvider.GetUtcNow().UtcDateTime;
        return ranges.Select((range, i) => new DataMigrationState
        {
            Name = migration.Name,
            Partition = i,
            RangeStart = range.Start.ToString(),
            RangeEnd = range.End.ToString(),
            Cursor = range.Start.ToString(),
            TotalRows = range.Rows,
            PausedDate = now,
        }).ToList();

        async Task<List<(Guid Start, Guid End, long Rows)>> ByScanAsync()
        {
            var step = Step(count, migration.PartitionCount);
            return Ranges(await KeysAsync(sql.Bounds(step)), step, migration.PartitionCount);
        }

        async Task<List<(Guid Start, Guid End, long Rows)>> ByHistogramAsync()
        {
            var steps = await db.Database.SqlQueryRaw<DataMigrationHistogramStep>(DataMigrationSql.HistogramSteps, sql.Table)
                .ToListAsync(cancellationToken);
            var result = new List<(Guid Start, Guid End, long Rows)>();
            var start = first;
            foreach (var (end, rows) in Boundaries(steps, migration.PartitionCount))
            {
                result.Add((start, end, rows));
                start = (await KeysAsync(sql.NextKey, end)).Single();
            }

            return [.. result, (start, start, 0)];
        }

        Task<List<Guid>> KeysAsync(string query, params object[] args) =>
            db.Database.SqlQueryRaw<Guid>(query, args).ToListAsync(cancellationToken);

        Task<long> CountAsync(string query, params object[] args) =>
            db.Database.SqlQueryRaw<long>(query, args).SingleAsync(cancellationToken);

        async Task<T> OrElseAsync<T>(string what, Func<Task<T>> preferred, Func<Task<T>> fallback)
        {
            try
            {
                return await preferred();
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Data migration {Name} failed its {Step}; scanning the table instead", migration.Name, what);
                return await fallback();
            }
        }
    }

    /// <summary>
    /// Rows per partition, rounded down so there are never fewer partitions than asked for. It's at least two, since
    /// <see cref="DataMigrationSql.Bounds"/> returns each partition's first and last row in pairs.
    /// </summary>
    internal static long Step(long count, int partitionCount) => Math.Max(2, count / partitionCount);

    /// <summary>
    /// The ranges between the keys <see cref="DataMigrationSql.Bounds"/> returns. Any past
    /// <paramref name="partitionCount"/> are left for the last to cover.
    /// </summary>
    internal static List<(Guid Start, Guid End, long Rows)> Ranges(IReadOnlyList<Guid> bounds, long step, int partitionCount) =>
        bounds.Chunk(2).Take(partitionCount).Select(pair => (pair[0], pair[^1], step)).ToList();

    /// <summary>
    /// The last key and estimated rows of every partition
    /// </summary>
    internal static List<(Guid End, long Rows)> Boundaries(IReadOnlyList<DataMigrationHistogramStep> steps, int partitionCount)
    {
        if (steps.Count < partitionCount)
        {
            throw new InvalidOperationException(
                $"The primary key's statistics have {steps.Count} steps, too few for {partitionCount} partitions. Update them with a sample, not a full scan.");
        }

        double total = 0;
        var ends = steps.Select(step => total += step.Rows).ToList();
        var boundaries = new List<(Guid End, long Rows)>();
        for (int i = 1, next = 0, previous = -1; i < partitionCount; i++, previous = next, next++)
        {
            // Leaves a step for each of the boundaries still to pick.
            var last = steps.Count - 1 - (partitionCount - i);
            next = Enumerable.Range(next, last - next + 1).MinBy(s => Math.Abs(ends[s] - total * i / partitionCount));
            boundaries.Add((steps[next].Key, (long)(ends[next] - (previous < 0 ? 0 : ends[previous]))));
        }

        return boundaries;
    }

    /// <summary>
    /// Runs the batch of rows from <paramref name="cursor"/> through <paramref name="rangeEnd"/>, inclusive. Writes
    /// nothing and returns null if <paramref name="renewLease"/> fails; it's null for a dry run, which never writes.
    /// </summary>
    private async Task<DataMigrationBatch?> RunBatchAsync<TEntity>(DataMigration<TEntity> migration, DbContext db,
        string cursor, string rangeEnd, Func<Task<bool>>? renewLease, CancellationToken cancellationToken) where TEntity : IDataMigrationEntity
    {
        var columns = migration.Columns;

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

        var unchanged = rows.Count - changes.Count - failures.Count;
        var (written, skipped) = (changes.Count, 0);
        if (renewLease is not null && changes.Count > 0)
        {
            if (!await renewLease())
            {
                return null;
            }

            (written, var writeFailures) = await WriteAsync(db, migration, changes, cancellationToken);
            failures.AddRange(writeFailures);
            skipped = changes.Count - written - writeFailures.Count;
        }

        var done = read.Count <= migration.BatchSize;
        return new(done ? cursor : read[^1].Id.ToString(), rows.Count, written, skipped, unchanged, failures, done);
    }

    private async Task<(int Written, List<DataMigrationFailure> Failures)> WriteAsync(DbContext db,
        DataMigration migration, List<DataMigrationChange> changes, CancellationToken cancellationToken)
    {
        if (IsSqlServer(db) && changes.Count > 1)
        {
            try
            {
                return (await ExecuteAsync(db, migration, changes, cancellationToken), []);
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
            // Retried once, for a write that lost a deadlock.
            for (var attempt = 1; attempt <= 2; attempt++)
            {
                try
                {
                    written += await ExecuteAsync(db, migration, [change], cancellationToken);
                    break;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    if (attempt == 2)
                    {
                        failures.Add(new(change.Id.ToString(), ex.GetType().Name));
                    }
                }
            }
        }

        return (written, failures);
    }

    /// <summary>Writes the changes in one statement, which on any provider but SQL Server takes only one change.</summary>
    private async Task<int> ExecuteAsync(DbContext db, DataMigration migration, List<DataMigrationChange> changes,
        CancellationToken cancellationToken)
    {
        if (!IsSqlServer(db))
        {
            var (row, args) = Sql(db, migration).UpdateRow(changes.Single());
            return await db.Database.ExecuteSqlRawAsync(row, args, cancellationToken);
        }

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

    private DataMigrationSql Sql(DbContext db, DataMigration migration) =>
        new(db.GetService<ISqlGenerationHelper>().DelimitIdentifier, IsSqlServer(db), migration.Table,
            migration.Columns.Inputs.Select(p => p.Name).ToList(), migration.Columns.Outputs.Select(p => p.Name).ToList());

    private static object?[] Values(PropertyInfo[] properties, object entity) =>
        properties.Select(p => p.GetValue(entity)).ToArray();

    private static bool Changed(PropertyInfo[] properties, object before, object after) =>
        properties.Any(p => !Same(p.GetValue(before), p.GetValue(after)));

    // Arrays compare by reference, so without this a binary value would always look changed and be rewritten.
    private static bool Same(object? a, object? b) =>
        a is byte[] x && b is byte[] y ? x.AsSpan().SequenceEqual(y) : Equals(a, b);

    private static bool IsSqlServer(DbContext db) => db.Database.ProviderName == "Microsoft.EntityFrameworkCore.SqlServer";
}
