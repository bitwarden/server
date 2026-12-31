using Bit.Infrastructure.EntityFramework.Pam.Repositories;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace Bit.Infrastructure.IntegrationTest.Pam;

public class PamWriteRetryTests
{
    [Theory]
    [InlineData("40P01", "Deadlock")]
    [InlineData("40001", "Deadlock")]
    [InlineData("55P03", "LockTimeout")]
    [InlineData("23505", "Other")]
    public void Classify_PostgresException_ReadsTheSqlState(string sqlState, string expectedKind)
    {
        var failure = PamWriteRetry.Classify(Postgres(sqlState));

        Assert.Equal(expectedKind, failure.ToString());
    }

    [Theory]
    [InlineData(5, "LockTimeout")]
    [InlineData(6, "LockTimeout")]
    [InlineData(19, "Other")]
    public void Classify_SqliteException_ReadsTheErrorCode(int errorCode, string expectedKind)
    {
        var failure = PamWriteRetry.Classify(new SqliteException("SQLite error", errorCode));

        Assert.Equal(expectedKind, failure.ToString());
    }

    [Theory]
    [InlineData("mysql", "GET_LOCK=0", "LockTimeout")]
    [InlineData("mysql", "GET_LOCK=NULL", "LockTimeout")]
    [InlineData("mssql", "sp_getapplock=-1", "LockTimeout")]
    [InlineData("mssql", "sp_getapplock=-2", "LockTimeout")]
    [InlineData("mssql", "sp_getapplock=-3", "Deadlock")]
    [InlineData("mssql", "sp_getapplock=-999", "LockTimeout")]
    public void Classify_NamedLockResult_ReadsTheResult(string dbSystem, string errorCode, string expectedKind)
    {
        var failure = PamWriteRetry.Classify(new PamWriteRetry.NamedLockException(dbSystem, errorCode));

        Assert.Equal(expectedKind, failure.ToString());
    }

    // MySqlException and SqlException have no public constructor, so these rows go through the code table only.
    [Theory]
    [InlineData("mysql", "1213", "Deadlock")]
    [InlineData("mysql", "3058", "Deadlock")]
    [InlineData("mysql", "1205", "LockTimeout")]
    [InlineData("mysql", "1062", "Other")]
    [InlineData("mssql", "1205", "Deadlock")]
    [InlineData("mssql", "2627", "Other")]
    public void KindOf_MySqlAndSqlServerCodes(string dbSystem, string errorCode, string expectedKind)
    {
        Assert.Equal(expectedKind, PamWriteRetry.KindOf(dbSystem, errorCode).ToString());
    }

    [Fact]
    public void Classify_DeadlockInsideDbUpdateException_IsADeadlock()
    {
        var wrapped = new InvalidOperationException("outer",
            new DbUpdateException("An error occurred while saving the entity changes.", Postgres("40P01")));

        var failure = PamWriteRetry.Classify(wrapped);

        Assert.Equal("Deadlock", failure.ToString());
    }

    [Fact]
    public void Classify_ExceptionWithNoDatabaseError_IsOther()
    {
        var failure = PamWriteRetry.Classify(new InvalidOperationException("outer", new TimeoutException()));

        Assert.Equal("Other", failure.ToString());
    }

    [Fact]
    public async Task RunAsync_DeadlockThenSuccess_ReturnsTheResultAfterOneRetry()
    {
        var attempts = 0;

        var result = await PamWriteRetry.RunAsync(async () =>
        {
            await Task.Yield();
            return ++attempts == 1 ? throw Postgres("40P01") : "created";
        });

        Assert.Equal("created", result);
        Assert.Equal(2, attempts);
    }

    [Fact]
    public async Task RunAsync_DeadlockOnEveryAttempt_ThrowsTheOriginalExceptionAfterThreeAttempts()
    {
        var deadlock = Postgres("40P01");
        var attempts = 0;

        var thrown = await Assert.ThrowsAsync<PostgresException>(() => PamWriteRetry.RunAsync<string>(async () =>
        {
            await Task.Yield();
            attempts++;
            throw deadlock;
        }));

        Assert.Same(deadlock, thrown);
        Assert.Equal(3, attempts);
    }

    [Fact]
    public async Task RunAsync_LockTimeout_ThrowsTheOriginalExceptionWithoutRetry()
    {
        var timeout = new PamWriteRetry.NamedLockException("mysql", "GET_LOCK=0");
        var attempts = 0;

        var thrown = await Assert.ThrowsAsync<PamWriteRetry.NamedLockException>(() => PamWriteRetry.RunAsync<string>(
            async () =>
            {
                await Task.Yield();
                attempts++;
                throw timeout;
            }));

        Assert.Same(timeout, thrown);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task RunAsync_OtherException_ThrowsItWithoutRetry()
    {
        var other = new InvalidOperationException("not a lock conflict");
        var attempts = 0;

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => PamWriteRetry.RunAsync<string>(async () =>
        {
            await Task.Yield();
            attempts++;
            throw other;
        }));

        Assert.Same(other, thrown);
        Assert.Equal(1, attempts);
    }

    private static PostgresException Postgres(string sqlState) => new("message", "ERROR", "ERROR", sqlState);
}
