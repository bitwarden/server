using System.Linq.Expressions;
using Bit.DataMigrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Bit.Infrastructure.IntegrationTest.DataMigrations;

public class DataMigrationRunnerTests
{
    private static readonly DataMigrationRunOptions _job = new(Scheduled: true);
    private static readonly DataMigrationRunOptions _startup = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory, DatabaseData]
    public async Task EnsurePartitionsAsync_SplitsIntoPausedPartitions(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, Values(10));
        var migration = new SampleMigration(table, partitionCount: 3);
        var runner = Runner(services, migration);

        await runner.EnsurePartitionsAsync(migration.Name, Ct);
        await runner.EnsurePartitionsAsync(migration.Name, Ct);

        var partitions = await Repository(services).GetManyAsync(migration.Name, Ct);
        Assert.Equal([3L, 3L, 4L], partitions.Select(p => p.TotalRows));
        Assert.All(partitions, p => Assert.NotNull(p.PausedDate));
        Assert.All(await runner.RunAsync(migration.Name, _job, Ct), r => Assert.Equal(PartitionRunStatus.Stopped, r.Status));
    }

    [Theory, DatabaseData]
    public async Task EnsurePartitionsAsync_OnePartition_RunsFromTheFirstKeyThroughTheLast(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, Values(10));
        var migration = new SampleMigration(table);

        await Runner(services, migration).EnsurePartitionsAsync(migration.Name, Ct);
        var partition = Assert.Single(await Repository(services).GetManyAsync(migration.Name, Ct));
        var result = Assert.Single(await Runner(services, migration).RunAsync(migration.Name, _startup, Ct));

        Assert.Equal((10L, 10L), (partition.TotalRows, result.Converted));
    }

    [Theory, DatabaseData]
    public async Task EnsurePartitionsAsync_OverTheThreshold_SplitsByHistogramOnSqlServer(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, Values(1000));
        if (await IsSqlServerAsync(services))
        {
            await table.UpdateStatisticsAsync();
        }

        var migration = new SampleMigration(table, batchSize: 100, partitionCount: 5);
        var runner = Runner(services, migration);
        runner.HistogramThreshold = 999;

        await runner.EnsurePartitionsAsync(migration.Name, Ct);
        // Rows after the split can fall outside its partitions, but none it covered may be missed or read twice.
        var results = await runner.RunAsync(migration.Name, _startup, Ct);

        var partitions = await Repository(services).GetManyAsync(migration.Name, Ct);
        Assert.Equal(1000, partitions.Sum(p => p.TotalRows));
        Assert.Equal(5, partitions.Count);
        Assert.All(results, r => Assert.InRange(r.Scanned, 100, 400));
        Assert.Equal((1000L, 1000L), (results.Sum(r => r.Scanned), results.Sum(r => r.Converted)));
        Assert.DoesNotContain(services.GetFakeLogCollector().GetSnapshot(), l => l.Message.Contains("scanning the table instead"));
    }

    [Theory, DatabaseData]
    public async Task EnsurePartitionsAsync_NoStatistics_ScansInstead(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, Values(100));
        var migration = new SampleMigration(table, partitionCount: 5);
        var runner = Runner(services, migration);
        runner.HistogramThreshold = 0;

        await runner.EnsurePartitionsAsync(migration.Name, Ct);

        Assert.Equal([20L, 20L, 20L, 20L, 20L],
            (await Repository(services).GetManyAsync(migration.Name, Ct)).Select(p => p.TotalRows));
        Assert.Equal(await IsSqlServerAsync(services) ? 1 : 0, services.GetFakeLogCollector().GetSnapshot()
            .Count(l => l.Message.Contains("scanning the table instead")));
    }

    [Theory, DatabaseData]
    public async Task ResetAsync_SplitFails_KeepsThePartitions(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, Values(3));
        var migration = new SampleMigration(table);
        var runner = Runner(services, migration);
        await runner.RunToCompletionAsync(migration.Name, Ct);
        migration.TableName = "DmTest_Missing";

        await Assert.ThrowsAnyAsync<Exception>(() => runner.ResetAsync(migration.Name, Ct));

        Assert.NotNull(Assert.Single(await Repository(services).GetManyAsync(migration.Name, Ct)).CompletedDate);
    }

    [Theory, DatabaseData]
    public async Task RunAsync_Scheduled_WaitsAsLongAsEachBatchTookUpToAMinute(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, Values(9));
        var time = new InstantTimeProvider();
        var batches = new Queue<TimeSpan>([TimeSpan.FromSeconds(3), TimeSpan.FromMinutes(5), TimeSpan.Zero]);
        var rows = 0;
        var migration = new SampleMigration(table)
        {
            OnTransform = _ =>
            {
                if (rows++ % 3 == 0)
                {
                    time.Advance(batches.Dequeue());
                }
            },
        };
        var runner = Runner(services, migration, time);
        await runner.EnsurePartitionsAsync(migration.Name, Ct);
        await Repository(services).ResumeAsync(migration.Name, Ct);

        Assert.Equal(PartitionRunStatus.Completed, Assert.Single(await runner.RunAsync(migration.Name, _job, Ct)).Status);
        Assert.Equal([TimeSpan.FromSeconds(3), TimeSpan.FromMinutes(1)], time.Waits);

        rows = 0;
        batches = new([TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3)]);
        await runner.ResetAsync(migration.Name, Ct);
        await runner.RunAsync(migration.Name, _startup, Ct);
        Assert.Equal(2, time.Waits.Count);
    }

    [Theory, DatabaseData]
    public async Task RunAsync_OnlyCaseOrTrailingSpacesChangedAfterRead_KeepsNewValueOnSqlServer(IServiceProvider services)
    {
        Assert.SkipUnless(await IsSqlServerAsync(services), "Other providers compare by the column's collation.");
        await using var table = await ScratchTable.CreateAsync(services, Values(3));
        var ids = (await table.ReadAllAsync()).ToDictionary(r => r.Value!, r => r.Id);
        var changes = new Dictionary<string, string> { ["v0"] = "V0", ["v1"] = "v1 " };
        var migration = ScratchCopyMigration.Copies(table, value =>
        {
            if (changes.TryGetValue(value!, out var changed))
            {
                table.UpdateAsync(ids[value!], changed).GetAwaiter().GetResult();
            }
        });
        var runner = Runner(services, migration);
        await runner.EnsurePartitionsAsync(migration.Name, Ct);

        var result = Assert.Single(await runner.RunAsync(migration.Name, _startup, Ct));

        Assert.Equal((1L, 2L), (result.Converted, result.Skipped));
        Assert.Equal([null, null, "V2"], (await table.ReadCopiesAsync()).Select(r => r.Copy).Order());
    }

    [Theory, DatabaseData]
    public async Task RunToCompletionAsync_ConvertsEveryRowOnceAcrossPartitions(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, Values(10).Append("DONE").Append("ALSO"));
        var migration = new SampleMigration(table, partitionCount: 3, maxParallelBatches: 3);

        Assert.True(await Runner(services, migration).RunToCompletionAsync(migration.Name, Ct));

        Assert.All(await table.ReadAllAsync(), r => Assert.Equal(r.Value?.ToUpperInvariant(), r.Value));
        var partitions = await Repository(services).GetManyAsync(migration.Name, Ct);
        Assert.All(partitions, p => Assert.NotNull(p.CompletedDate));
        Assert.Equal((12L, 10L, 0L), (partitions.Sum(p => p.RowsScanned), partitions.Sum(p => p.RowsConverted),
            partitions.Sum(p => p.RowsSkippedByRace)));
    }

    [Theory, DatabaseData]
    public async Task RunToCompletionAsync_EmptyTable_CompletesWithoutPartitions(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, []);
        var migration = new SampleMigration(table, partitionCount: 3);

        Assert.True(await Runner(services, migration).RunToCompletionAsync(migration.Name, Ct));

        Assert.Empty(await Repository(services).GetManyAsync(migration.Name, Ct));
    }

    [Theory, DatabaseData]
    public async Task RunToCompletionAsync_FailedRows_LoggedByKeyAndOthersConvert(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, ["a", "throw", "b", "cas-throw", "c"]);
        var migration = new SampleMigration(table, batchSize: 10);
        var logs = services.GetFakeLogCollector();

        Assert.False(await Runner(services, migration).RunToCompletionAsync(migration.Name, Ct));

        var rows = (await table.ReadAllAsync()).ToDictionary(r => r.Value!, r => r.Id);
        Assert.Equal(["A", "B", "C", "cas-throw", "throw"], rows.Keys.Order(StringComparer.Ordinal));
        var partition = Assert.Single(await Repository(services).GetManyAsync(migration.Name, Ct));
        Assert.Equal((3L, 2L), (partition.RowsConverted, partition.RowsFailed));
        var messages = logs.GetSnapshot().Where(l => l.Category == typeof(DataMigrationRunner).FullName).Select(l => l.Message).ToList();
        var failures = messages.Where(m => m.Contains("failed to convert row")).ToList();
        Assert.Equal(2, failures.Count);
        Assert.Contains(failures, m => m.Contains(rows["throw"].ToString()));
        Assert.Contains(failures, m => m.Contains(rows["cas-throw"].ToString()));
        Assert.DoesNotContain(messages, m => m.Contains("cas-throw") || m.Contains("boom"));
    }

    [Theory, DatabaseData]
    public async Task ResetAsync_SplitsAgain_ConvertingRowsWrittenSinceAndSkippingTheRest(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, Values(5));
        var migration = new SampleMigration(table);
        var runner = Runner(services, migration);
        await runner.RunToCompletionAsync(migration.Name, Ct);
        await table.InsertAsync(Values(3));

        await runner.ResetAsync(migration.Name, Ct);
        var partition = Assert.Single(await Repository(services).GetManyAsync(migration.Name, Ct));
        var result = Assert.Single(await runner.RunAsync(migration.Name, _startup, Ct));

        Assert.Equal(8, partition.TotalRows);
        Assert.NotNull(partition.PausedDate);
        Assert.Equal((PartitionRunStatus.Completed, 8L, 3L, 0L, 5L),
            (result.Status, result.Scanned, result.Converted, result.Skipped, result.Unchanged));
    }

    [Theory, DatabaseData]
    public async Task RunAsync_OnePartitionThrows_OthersComplete(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, Values(9));
        var migration = new SampleMigration(table, partitionCount: 3, maxParallelBatches: 3);
        var runner = Runner(services, migration);
        await runner.EnsurePartitionsAsync(migration.Name, Ct);
        await using (var scope = services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<DbContext>().Set<DataMigrationState>()
                .Where(s => s.Name == migration.Name && s.Partition == 1)
                .ExecuteUpdateAsync(u => u.SetProperty(s => s.Cursor, "not-a-key"), Ct);
        }

        var results = await runner.RunAsync(migration.Name, _startup, Ct);

        Assert.Equal([PartitionRunStatus.Completed, PartitionRunStatus.Error, PartitionRunStatus.Completed], results.Select(r => r.Status));
    }

    [Theory, DatabaseData]
    public async Task RunAsync_RecordsMetricsPerBatch(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, ["a", "B", "throw", "c"]);
        var migration = new SampleMigration(table);
        var runner = Runner(services, migration);
        var (rows, pending, duration) = Collectors(services);
        await runner.EnsurePartitionsAsync(migration.Name, Ct);

        await runner.RunAsync(migration.Name, _startup, Ct);

        var outcomes = rows.GetMeasurementSnapshot().GroupBy(m => m.Tags["migration.outcome"]).ToDictionary(g => g.Key!, g => g.Sum(m => m.Value));
        Assert.Equal(new Dictionary<object, long> { ["Succeeded"] = 2, ["Skipped"] = 0, ["Unchanged"] = 1, ["Failed"] = 1 }, outcomes);
        Assert.Equal([1L, 0L], pending.GetMeasurementSnapshot().Select(m => m.Value));
        Assert.Equal(2, duration.GetMeasurementSnapshot().Count);
        Assert.All(rows.GetMeasurementSnapshot().Concat(pending.GetMeasurementSnapshot()), m =>
        {
            Assert.Equal(migration.Name, m.Tags["migration.name"]);
            Assert.Equal("0", m.Tags["migration.partition.name"]);
        });
    }

    [Theory, DatabaseData]
    public async Task RunAsync_RowsDeletedSinceTheSplit_RecordsNoPendingRowsOnCompletion(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, Values(4));
        var migration = new SampleMigration(table);
        var runner = Runner(services, migration);
        var (_, pending, _) = Collectors(services);
        await runner.EnsurePartitionsAsync(migration.Name, Ct);
        await table.DeleteAsync((await table.ReadAllAsync())[0].Id);

        Assert.Equal(PartitionRunStatus.Completed, Assert.Single(await runner.RunAsync(migration.Name, _startup, Ct)).Status);

        Assert.Equal(0L, Assert.Single(pending.GetMeasurementSnapshot()).Value);
    }

    [Theory, DatabaseData]
    public async Task RunAsync_MaxBatches_CheckpointsAndResumes(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, Values(10));
        var migration = new SampleMigration(table);
        var runner = Runner(services, migration);
        await runner.EnsurePartitionsAsync(migration.Name, Ct);

        var first = Assert.Single(await runner.RunAsync(migration.Name, _startup with { MaxBatches = 2 }, Ct));
        var second = Assert.Single(await runner.RunAsync(migration.Name, _startup, Ct));

        Assert.Equal((PartitionRunStatus.BatchLimit, 6L, 2), (first.Status, first.Converted, first.BatchDurations.Count));
        Assert.Equal((PartitionRunStatus.Completed, 4L), (second.Status, second.Converted));
    }

    [Theory, DatabaseData]
    public async Task RunAsync_DryRun_WritesNothing(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, ["a", "B", "throw"]);
        var migration = new SampleMigration(table);
        var runner = Runner(services, migration);
        await runner.EnsurePartitionsAsync(migration.Name, Ct);
        var before = (await table.ReadAllAsync(), await Repository(services).GetManyAsync(migration.Name, Ct));

        var result = Assert.Single(await runner.RunAsync(migration.Name, _job with { DryRun = true }, Ct));

        Assert.Equal((PartitionRunStatus.Completed, 1L, 1L, 1L), (result.Status, result.Converted, result.Unchanged, result.Failed));
        Assert.Equal(before.Item1.OrderBy(r => r.Id), (await table.ReadAllAsync()).OrderBy(r => r.Id));
        Assert.Equivalent(before.Item2, await Repository(services).GetManyAsync(migration.Name, Ct));
    }

    [Theory, DatabaseData]
    public async Task RunAsync_RowChangedAfterRead_KeepsNewValue(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, Values(3));
        var raced = (await table.ReadAllAsync()).Single(r => r.Value == "v0").Id;
        var migration = new SampleMigration(table)
        {
            OnTransform = value =>
            {
                if (value == "v0")
                {
                    table.UpdateAsync(raced, "changed").GetAwaiter().GetResult();
                }
            },
        };
        var runner = Runner(services, migration);
        await runner.EnsurePartitionsAsync(migration.Name, Ct);

        var result = Assert.Single(await runner.RunAsync(migration.Name, _startup, Ct));

        Assert.Equal((2L, 1L, 0L), (result.Converted, result.Skipped, result.Unchanged));
        Assert.Equal("changed", (await table.ReadAllAsync()).Single(r => r.Id == raced).Value);
    }

    [Theory, DatabaseData]
    public async Task RunAsync_PausedMidRun_JobStopsAndStartupFinishes(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, Values(6));
        var repository = Repository(services);
        var migration = new SampleMigration(table)
        {
            OnTransform = _ => repository.PauseAsync(table.Name).GetAwaiter().GetResult(),
        };
        var runner = Runner(services, migration);
        await runner.EnsurePartitionsAsync(migration.Name, Ct);
        await repository.ResumeAsync(migration.Name, Ct);

        Assert.Equal(PartitionRunStatus.Stopped, Assert.Single(await runner.RunAsync(migration.Name, _job, Ct)).Status);
        Assert.True(await runner.RunToCompletionAsync(migration.Name, Ct));
    }

    [Theory, DatabaseData]
    public async Task RunAsync_WhileAnotherRunHoldsThePartition_Stops(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, Values(3));
        IReadOnlyList<PartitionRunResult>? second = null;
        DataMigrationRunner? runner = null;
        var migration = new SampleMigration(table)
        {
            OnTransform = _ => second ??= runner!.RunAsync(table.Name, _startup, Ct).GetAwaiter().GetResult(),
        };
        runner = Runner(services, migration);
        await runner.EnsurePartitionsAsync(migration.Name, Ct);

        var first = Assert.Single(await runner.RunAsync(migration.Name, _startup, Ct));

        Assert.Equal((PartitionRunStatus.Completed, 3L), (first.Status, first.Converted));
        Assert.Equal((PartitionRunStatus.Stopped, 0L), (Assert.Single(second!).Status, second![0].Scanned));
        Assert.Equal(3, Assert.Single(await Repository(services).GetManyAsync(migration.Name, Ct)).RowsScanned);
    }

    [Theory, DatabaseData]
    public async Task RunAsync_LeaseLostBeforeTheWrite_WritesNothing(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, Values(3));
        var migration = new SampleMigration(table)
        {
            OnTransform = _ =>
            {
                using var scope = services.CreateScope();
                scope.ServiceProvider.GetRequiredService<DbContext>().Set<DataMigrationState>()
                    .Where(s => s.Name == table.Name).ExecuteUpdate(u => u.SetProperty(s => s.LeaseOwner, "other"));
            },
        };
        var runner = Runner(services, migration);
        await runner.EnsurePartitionsAsync(migration.Name, Ct);

        var result = Assert.Single(await runner.RunAsync(migration.Name, _startup, Ct));

        Assert.Equal((PartitionRunStatus.Stopped, 0L), (result.Status, result.Converted));
        Assert.Equal(Values(3).Order(), (await table.ReadAllAsync()).Select(r => r.Value).Order());
        Assert.Equal("other", Assert.Single(await Repository(services).GetManyAsync(migration.Name, Ct)).LeaseOwner);
    }

    [Theory, DatabaseData]
    public async Task RunToCompletionAsync_WaitsOutAnotherOwnersLease(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, Values(3));
        var migration = new SampleMigration(table);
        var runner = Runner(services, migration);
        await runner.EnsurePartitionsAsync(migration.Name, Ct);
        var partition = Assert.Single(await Repository(services).GetManyAsync(migration.Name, Ct));
        await Repository(services).AcquireLeaseAsync(partition.Id, "other", TimeSpan.FromSeconds(2), false, Ct);

        Assert.Equal(PartitionRunStatus.Stopped, Assert.Single(await runner.RunAsync(migration.Name, _startup, Ct)).Status);
        Assert.True(await runner.RunToCompletionAsync(migration.Name, Ct));
    }

    [Theory, DatabaseData]
    public async Task RunAsync_RowFailsToWriteOnce_IsWrittenByTheRetry(IServiceProvider services)
    {
        Assert.SkipUnless(await IsSqlServerAsync(services), "The failure is set up in SQL Server's SQL.");
        await using var table = await ScratchTable.CreateAsync(services, ["a"]);
        await table.FailFirstUpdateAsync();
        try
        {
            var migration = new SampleMigration(table);
            var runner = Runner(services, migration);
            await runner.EnsurePartitionsAsync(migration.Name, Ct);

            var result = Assert.Single(await runner.RunAsync(migration.Name, _startup, Ct));

            Assert.Equal((1L, 0L), (result.Converted, result.Failed));
            Assert.Equal("A", Assert.Single(await table.ReadAllAsync()).Value);
        }
        finally
        {
            await table.DropUpdateSequenceAsync();
        }
    }

    [Theory, DatabaseData]
    public async Task RunAsync_NullValues_AreReadAndWritten(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, [null, "to-null", null]);
        var migration = new SampleMigration(table);

        Assert.True(await Runner(services, migration).RunToCompletionAsync(migration.Name, Ct));

        Assert.Equal([null, "was-null", "was-null"], (await table.ReadAllAsync()).Select(r => r.Value).Order());
    }

    [Theory, DatabaseData]
    public async Task RunAsync_ValueTooLongForItsColumn_IsNeverTruncated(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, ["too-long", "a"]);
        var migration = new SampleMigration(table);

        await Runner(services, migration).RunToCompletionAsync(migration.Name, Ct);

        Assert.Contains(await table.ReadAllAsync(), r => r.Value == "A");
        Assert.DoesNotContain(await table.ReadAllAsync(), r => r.Value == new string('X', 50));
    }

    [Theory, DatabaseData]
    public async Task RunToCompletionAsync_ToADestination_ConvertsIntoItAndLeavesTheColumn(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, Values(4).Append(null));
        var migration = ScratchCopyMigration.Copies(table);

        Assert.True(await Runner(services, migration).RunToCompletionAsync(migration.Name, Ct));

        var rows = await table.ReadCopiesAsync();
        Assert.Equal(Values(4).Append(null).Order(), rows.Select(r => r.Value).Order());
        Assert.All(rows, r => Assert.Equal(r.Value?.ToUpperInvariant() ?? "was-null", r.Copy));
        Assert.Equal(5L, Assert.Single(await Repository(services).GetManyAsync(migration.Name, Ct)).RowsConverted);
    }

    [Theory, DatabaseData]
    public async Task RunAsync_ToADestination_ColumnChangedAfterRead_LeavesTheDestination(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, Values(3));
        var raced = (await table.ReadAllAsync()).Single(r => r.Value == "v0").Id;
        var migration = ScratchCopyMigration.Copies(table, value =>
        {
            if (value == "v0")
            {
                table.UpdateAsync(raced, "changed").GetAwaiter().GetResult();
            }
        });
        var runner = Runner(services, migration);
        await runner.EnsurePartitionsAsync(migration.Name, Ct);

        var result = Assert.Single(await runner.RunAsync(migration.Name, _startup, Ct));

        Assert.Equal((2L, 1L), (result.Converted, result.Skipped));
        Assert.Null((await table.ReadCopiesAsync()).Single(r => r.Id == raced).Copy);
    }

    [Theory, DatabaseData]
    public async Task RunAsync_ToADestination_DestinationChangedAfterRead_IsOverwrittenFromTheColumn(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, Values(3));
        var raced = (await table.ReadAllAsync()).Single(r => r.Value == "v0").Id;
        var migration = ScratchCopyMigration.Copies(table, value =>
        {
            if (value == "v0")
            {
                table.UpdateAsync(raced, "changed", "Copy").GetAwaiter().GetResult();
            }
        });
        var runner = Runner(services, migration);
        await runner.EnsurePartitionsAsync(migration.Name, Ct);

        var result = Assert.Single(await runner.RunAsync(migration.Name, _startup, Ct));

        Assert.Equal((3L, 0L), (result.Converted, result.Skipped));
        Assert.Equal("V0", (await table.ReadCopiesAsync()).Single(r => r.Id == raced).Copy);
    }

    [Theory, DatabaseData]
    public async Task RunAsync_ToADestination_AgainAfterCompleting_WritesNothing(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, Values(4));
        var migration = ScratchCopyMigration.Copies(table);
        var runner = Runner(services, migration);
        await runner.RunToCompletionAsync(migration.Name, Ct);

        await runner.ResetAsync(migration.Name, Ct);
        var result = Assert.Single(await runner.RunAsync(migration.Name, _startup, Ct));

        Assert.Equal((4L, 0L, 0L, 4L), (result.Scanned, result.Converted, result.Skipped, result.Unchanged));
    }

    [Theory, DatabaseData]
    public async Task RunAsync_BinaryValues_ConvertOnceAndAgainWritesNothing(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, Values(4));
        foreach (var (row, i) in (await table.ReadAllAsync()).Select((row, i) => (row, i)))
        {
            await table.SetBytesAsync(row.Id, [(byte)i, 1, 2]);
        }

        var migration = new BinaryMigration(table);
        var runner = Runner(services, migration);
        await runner.EnsurePartitionsAsync(migration.Name, Ct);

        var first = Assert.Single(await runner.RunAsync(migration.Name, _startup, Ct));
        await runner.ResetAsync(migration.Name, Ct);
        var again = Assert.Single(await runner.RunAsync(migration.Name, _startup, Ct));

        Assert.Equal((4L, 0L), (first.Converted, again.Converted));
        Assert.All(await table.ReadBytesAsync(), r => Assert.All(r.Bytes!, b => Assert.True(b >= 0x80)));
    }

    [Theory, DatabaseData]
    public async Task RunAsync_AnotherInputChangedAfterRead_LeavesTheOutputs(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, Values(3));
        var raced = (await table.ReadAllAsync()).Single(r => r.Value == "v0").Id;
        var migration = new ScratchCopyMigration(table.Name, r => new { r.Value, r.Copy }, r => r.Value, r =>
        {
            if (r.Value == "v0")
            {
                table.UpdateAsync(raced, "changed", "Copy").GetAwaiter().GetResult();
            }

            return r with { Value = r.Value + (r.Copy ?? "-") };
        });
        var runner = Runner(services, migration);
        await runner.EnsurePartitionsAsync(migration.Name, Ct);

        var result = Assert.Single(await runner.RunAsync(migration.Name, _startup, Ct));

        Assert.Equal((2L, 1L), (result.Converted, result.Skipped));
        Assert.Equal(["v0", "v1-", "v2-"], (await table.ReadAllAsync()).Select(r => r.Value).Order(StringComparer.Ordinal));
    }

    [Theory, DatabaseData]
    public async Task RunToCompletionAsync_TwoOutputs_WritesBoth(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, Values(5));
        var migration = new ScratchCopyMigration(table.Name, r => r.Value, r => new { r.Value, r.Copy },
            r => r with { Value = r.Value!.ToUpperInvariant(), Copy = r.Value });

        Assert.True(await Runner(services, migration).RunToCompletionAsync(migration.Name, Ct));

        Assert.All(await table.ReadCopiesAsync(), r => Assert.Equal(r.Copy!.ToUpperInvariant(), r.Value));
        Assert.Equal(Values(5).Order(), (await table.ReadCopiesAsync()).Select(r => r.Copy).Order());
    }

    [Theory, DatabaseData]
    public async Task RunAsync_TransformChangesANonOutput_FailsTheRow(IServiceProvider services)
    {
        await using var table = await ScratchTable.CreateAsync(services, Values(3));
        var migration = new ScratchCopyMigration(table.Name, r => r.Value, r => r.Copy,
            r => r with { Value = "changed", Copy = "copied" });
        var runner = Runner(services, migration);
        await runner.EnsurePartitionsAsync(migration.Name, Ct);

        var result = Assert.Single(await runner.RunAsync(migration.Name, _startup, Ct));

        Assert.Equal((0L, 3L), (result.Converted, result.Failed));
        Assert.All(await table.ReadCopiesAsync(), r => Assert.Null(r.Copy));
        Assert.Equal(Values(3).Order(), (await table.ReadAllAsync()).Select(r => r.Value).Order());
    }

    [Theory]
    [InlineData(10, 3, 3)]
    [InlineData(9, 3, 3)]
    [InlineData(101, 50, 50)]
    [InlineData(149, 50, 50)]
    [InlineData(5, 3, 3)]
    [InlineData(3, 3, 2)]
    [InlineData(2, 3, 1)]
    [InlineData(1, 2, 1)]
    public void Ranges_AreAsManyAsAskedForIfEachCanHoldTwoRows(int count, int partitions, int expected)
    {
        var step = DataMigrationRunner.Step(count, partitions);
        // What Bounds returns for keys 1..count.
        var bounds = Enumerable.Range(1, count).Where(rn => rn % step is 0 or 1).Select(Key).ToList();

        var ranges = DataMigrationRunner.Ranges(bounds, step, partitions);

        Assert.Equal(expected, ranges.Count);
        Assert.Equal(Enumerable.Range(0, expected).Select(i => Key((int)(i * step + 1))), ranges.Select(r => r.Start));
        Assert.All(ranges.SkipLast(1), (r, i) => Assert.Equal(Key((int)((i + 1) * step)), r.End));
    }

    [Fact]
    public void Boundaries_SplitEvenSteps_Evenly()
    {
        var steps = Enumerable.Range(1, 100).Select(i => new DataMigrationHistogramStep(Key(i), 10)).ToList();

        Assert.Equal([(Key(25), 250L), (Key(50), 250L), (Key(75), 250L)], DataMigrationRunner.Boundaries(steps, 4));
    }

    [Fact]
    public void Boundaries_UnevenOrFewSteps_NeverRepeatOneOrUseTheLast()
    {
        // Half the rows are in the first step, so every boundary would rather be there.
        var steps = Enumerable.Range(1, 5).Select(i => new DataMigrationHistogramStep(Key(i), i == 1 ? 1000 : 1)).ToList();

        Assert.Equal([Key(1), Key(2), Key(3), Key(4)], DataMigrationRunner.Boundaries(steps, 5).Select(b => b.End));
        Assert.Throws<InvalidOperationException>(() => DataMigrationRunner.Boundaries(steps, 6));
    }

    private static Guid Key(int key) => new(key, 0, 0, new byte[8]);

    [Theory]
    [InlineData(0, 1, 1, "BatchSize")]
    [InlineData(10_001, 1, 1, "BatchSize")]
    [InlineData(1, 0, 1, "PartitionCount")]
    [InlineData(1, 51, 1, "PartitionCount")]
    [InlineData(1, 1, -1, "MaxParallelBatches")]
    [InlineData(1, 1, 9, "MaxParallelBatches")]
    public async Task Constructor_SettingOutOfRange_Throws(int batchSize, int partitionCount, int maxParallelBatches, string setting)
    {
        await using var services = new ServiceCollection().AddLogging().AddDataMigrations<DbContext>().BuildServiceProvider();
        var migration = new SampleMigration(new ScratchTable(services), batchSize, partitionCount, maxParallelBatches);

        Assert.Contains(setting, Assert.Throws<InvalidOperationException>(() => Runner(services, migration)).Message);
    }

    [Fact]
    public void Columns_InputsAndOutputsOfProperties_Builds()
    {
        Columns(r => new { r.Value, r.Copy }, r => r.Copy);
    }

    [Fact]
    public void Columns_SelectingAnythingButProperties_Throws()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Columns(r => new { r.Value, r.Copy }, r => r.Value + "x"));

        Assert.Contains("must select properties", ex.Message);
    }

    [Fact]
    public void Columns_SelectingNothingOrId_Throws()
    {
        Assert.Contains("besides Id", Assert.Throws<InvalidOperationException>(() => Columns(r => new { r.Value, r.Copy }, r => new { })).Message);
        Assert.Contains("besides Id", Assert.Throws<InvalidOperationException>(() => Columns(r => new { r.Value, r.Copy }, r => r.Id)).Message);
    }

    [Fact]
    public void Columns_PropertyNeitherInputNorOutput_Throws()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Columns(r => r.Value, r => r.Value));

        Assert.Contains("reads Copy but neither inputs nor outputs it", ex.Message);
    }

    private static DataMigrationColumns Columns(Expression<Func<ScratchCopyRow, object?>> inputs,
        Expression<Func<ScratchCopyRow, object?>> outputs) =>
        new ScratchCopyMigration("M", inputs, outputs, r => r).Columns;

    private static IEnumerable<string?> Values(int count) => Enumerable.Range(0, count).Select(i => $"v{i}");

    private static DataMigrationStateRepository Repository(IServiceProvider services) =>
        services.GetRequiredService<DataMigrationStateRepository>();

    private static async Task<bool> IsSqlServerAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        return scope.ServiceProvider.GetRequiredService<DbContext>().Database.ProviderName == "Microsoft.EntityFrameworkCore.SqlServer";
    }

    private static DataMigrationRunner Runner(IServiceProvider services, DataMigration migration, TimeProvider? timeProvider = null)
    {
        var runner = ActivatorUtilities.CreateInstance<DataMigrationRunner>(services, new[] { migration },
            timeProvider ?? TimeProvider.System);
        runner.RetryDelay = runner.ErrorDelay = TimeSpan.FromMilliseconds(200);
        return runner;
    }

    private static (MetricCollector<long>, MetricCollector<long>, MetricCollector<double>) Collectors(IServiceProvider services)
    {
        var factory = services.GetRequiredService<System.Diagnostics.Metrics.IMeterFactory>();
        return (new(factory, DataMigrationMetrics.MeterName, "bitwarden.datamigration.rows"),
            new(factory, DataMigrationMetrics.MeterName, "bitwarden.datamigration.pending_rows"),
            new(factory, DataMigrationMetrics.MeterName, "bitwarden.datamigration.batch.duration"));
    }

    /// <summary>Records each wait and ends it at once.</summary>
    private class InstantTimeProvider : FakeTimeProvider
    {
        public List<TimeSpan> Waits { get; } = [];

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Waits.Add(dueTime);
            return System.CreateTimer(callback, state, TimeSpan.Zero, period);
        }
    }
}
