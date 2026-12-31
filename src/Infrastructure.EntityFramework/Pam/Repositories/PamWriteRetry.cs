using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using MySqlConnector;
using Npgsql;

namespace Bit.Infrastructure.EntityFramework.Pam.Repositories;

/// <summary>
/// Runs a PAM write again only when the database stopped it as a deadlock victim. A lock time-out already used its
/// full wait, so it does not run again.
/// </summary>
internal static class PamWriteRetry
{
    private const int MaxAttempts = 3;

    internal enum FailureKind
    {
        Other,
        Deadlock,
        LockTimeout,
    }

    /// <summary>
    /// The database did not give a named lock. ErrorCode holds the lock function and its result, for example
    /// "GET_LOCK=0".
    /// </summary>
    internal sealed class NamedLockException(string dbSystem, string errorCode)
        : Exception($"The database did not give the PAM named lock: {errorCode}.")
    {
        public string DbSystem { get; } = dbSystem;
        public string ErrorCode { get; } = errorCode;
    }

    public static async Task<T> RunAsync<T>(Func<Task<T>> attempt)
    {
        for (var n = 1; ; n++)
        {
            try
            {
                return await attempt();
            }
            catch (Exception e) when (n < MaxAttempts && Classify(e) == FailureKind.Deadlock)
            {
                // The database rolled back the attempt, so the next attempt starts from a new transaction.
            }

            // A random wait stops two victims from colliding again.
            await Task.Delay(Random.Shared.Next(0, 25 << (n - 1)));
        }
    }

    /// <summary>Classifies the first database error in the exception or in its inner exceptions.</summary>
    public static FailureKind Classify(Exception exception)
    {
        for (var e = exception; e is not null; e = e.InnerException)
        {
            (string DbSystem, string ErrorCode)? error = e switch
            {
                PostgresException pg => ("postgresql", pg.SqlState),
                MySqlException my => ("mysql", my.Number.ToString(CultureInfo.InvariantCulture)),
                SqlException ms => ("mssql", ms.Errors.Cast<SqlError>().Any(sqlError => sqlError.Number == 1205)
                    ? "1205"
                    : ms.Number.ToString(CultureInfo.InvariantCulture)),
                SqliteException lite => ("sqlite", lite.SqliteErrorCode.ToString(CultureInfo.InvariantCulture)),
                NamedLockException named => (named.DbSystem, named.ErrorCode),
                _ => null,
            };
            if (error is { } found)
            {
                return KindOf(found.DbSystem, found.ErrorCode);
            }
        }

        return FailureKind.Other;
    }

    /// <remarks>
    /// The key is the database system and the error code together, because one code can have two meanings. 1205 is
    /// a deadlock on SQL Server and a lock wait time-out on MySQL.
    /// </remarks>
    internal static FailureKind KindOf(string dbSystem, string errorCode) => (dbSystem, errorCode) switch
    {
        // Read Committed does not cause 40001. If it occurs, a retry is correct.
        ("postgresql", "40P01" or "40001") => FailureKind.Deadlock,
        ("postgresql", "55P03") => FailureKind.LockTimeout,
        // MariaDB gives 1213 for a named lock deadlock. MySQL gives 3058.
        ("mysql", "1213" or "3058") => FailureKind.Deadlock,
        ("mysql", "1205" or "GET_LOCK=0" or "GET_LOCK=NULL") => FailureKind.LockTimeout,
        ("mssql", "1205" or "sp_getapplock=-3") => FailureKind.Deadlock,
        ("mssql", "sp_getapplock=-1" or "sp_getapplock=-2" or "sp_getapplock=-999") => FailureKind.LockTimeout,
        // SQLITE_BUSY and SQLITE_LOCKED come after the busy time-out.
        ("sqlite", "5" or "6") => FailureKind.LockTimeout,
        _ => FailureKind.Other,
    };
}
