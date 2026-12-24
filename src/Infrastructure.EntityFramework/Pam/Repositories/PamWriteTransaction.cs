using System.Buffers.Binary;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Bit.Infrastructure.EntityFramework.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Bit.Infrastructure.EntityFramework.Pam.Repositories;

/// <summary>
/// The transaction of a PAM write. It runs at Read Committed. The write takes its named locks first, then it does its
/// checks, each as a separate statement, then it writes.
/// </summary>
/// <remarks>
/// <para>
/// Postgres: pg_advisory_xact_lock. The database releases the lock at commit or rollback.
/// MySQL and MariaDB: GET_LOCK. The lock stays with the session after the commit, so the dispose releases it.
/// SQL Server (EF runs on SQL Server only in tests): sp_getapplock, with the name that the stored procedures use.
/// SQLite: no named lock. EF starts the Read Committed transaction as BEGIN IMMEDIATE, so one writer at a time
/// holds the database.
/// </para>
/// <para>
/// A GET_LOCK lock applies to one server only. So a MySQL or MariaDB cluster with more than one primary server, for
/// example Galera or Group Replication, is not supported.
/// </para>
/// <para>
/// MySQL with binlog_format=STATEMENT refuses a Read Committed write with error 1665. The default formats work: ROW on
/// MySQL and MIXED on MariaDB.
/// </para>
/// </remarks>
internal sealed class PamWriteTransaction : IAsyncDisposable
{
    // The stored procedures use @LockTimeout = 10000.
    private const int LockTimeoutSeconds = 10;

    private readonly DatabaseContext _context;
    private readonly IDbContextTransaction _transaction;
    private readonly List<string> _mySqlLocks = [];
    private int _lastOrder = -1;

    private PamWriteTransaction(DatabaseContext context, IDbContextTransaction transaction)
    {
        _context = context;
        _transaction = transaction;
    }

    /// <summary>
    /// Opens the connection of <paramref name="dbContext"/> and starts a Read Committed transaction on it.
    /// </summary>
    public static async Task<PamWriteTransaction> BeginAsync(DatabaseContext dbContext)
    {
        // One session holds the transaction and the MySQL named locks, so RELEASE_LOCK runs where GET_LOCK ran.
        await dbContext.Database.OpenConnectionAsync();
        var transaction = new PamWriteTransaction(dbContext,
            await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted));
        if (dbContext.Database.IsNpgsql())
        {
            // This limit applies to each lock wait in the transaction, as @LockTimeout does for sp_getapplock.
            await transaction.ExecuteScalarAsync("SET LOCAL lock_timeout = '10s'");
        }

        return transaction;
    }

    /// <summary>
    /// Takes each named lock in the sequence of <see cref="PamLockKey.Order"/>. Each lock is a separate statement, so
    /// the next statement sees all the data that the last holder committed.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The order of a key is not larger than the order of the last key that this transaction took, or the transaction
    /// already claimed a row.
    /// </exception>
    public async Task LockAsync(params PamLockKey[] keys)
    {
        var database = _context.Database;
        foreach (var key in keys.OrderBy(k => k.Order))
        {
            if (key.Order <= _lastOrder)
            {
                throw new InvalidOperationException(
                    $"A PAM write took lock order {_lastOrder} and then asked for lock order {key.Order}.");
            }

            _lastOrder = key.Order;
            if (database.IsNpgsql())
            {
                await ExecuteScalarAsync("SELECT pg_advisory_xact_lock(@key)", ("@key", key.PostgresKey));
            }
            else if (database.IsMySql())
            {
                var name = key.MySqlName(database.GetDbConnection().Database);
                var result = await ExecuteScalarAsync("SELECT GET_LOCK(@name, @timeout)",
                    ("@name", name), ("@timeout", LockTimeoutSeconds));
                var text = result is null or DBNull ? "NULL" : Convert.ToString(result, CultureInfo.InvariantCulture);
                if (text != "1")
                {
                    throw new PamWriteRetry.NamedLockException("mysql", $"GET_LOCK={text}");
                }

                _mySqlLocks.Add(name);
            }
            else if (database.IsSqlServer())
            {
                var result = Convert.ToInt32(await ExecuteScalarAsync(
                    "DECLARE @result int; " +
                    "EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', " +
                    "@LockOwner = 'Transaction', @LockTimeout = @timeout; " +
                    "SELECT @result;",
                    ("@resource", key.Name), ("@timeout", LockTimeoutSeconds * 1000)), CultureInfo.InvariantCulture);
                if (result < 0)
                {
                    throw new PamWriteRetry.NamedLockException("mssql",
                        $"sp_getapplock={result.ToString(CultureInfo.InvariantCulture)}");
                }
            }
        }
    }

    /// <summary>
    /// Claims a row with <paramref name="claim"/>, for example a no-op UPDATE. After a claim, <see cref="LockAsync"/>
    /// refuses all named locks. MySQL does not find a deadlock between a named lock and a row lock, so each transaction
    /// takes its named locks before its row locks.
    /// </summary>
    public Task ClaimAsync(Func<DatabaseContext, Task> claim)
    {
        // A row lock comes after all named locks in the lock order.
        _lastOrder = int.MaxValue;
        return claim(_context);
    }

    public Task CommitAsync() => _transaction.CommitAsync();

    public Task RollbackAsync() => _transaction.RollbackAsync();

    public async ValueTask DisposeAsync()
    {
        try
        {
            // Without a commit, this rolls back.
            await _transaction.DisposeAsync();
        }
        finally
        {
            // The release comes after the transaction ends. An earlier release lets the next holder read before the
            // commit.
            for (var i = _mySqlLocks.Count - 1; i >= 0; i--)
            {
                try
                {
                    await ExecuteScalarAsync("DO RELEASE_LOCK(@name)", ("@name", _mySqlLocks[i]));
                }
                catch (DbException)
                {
                    // The pool resets the session at its next use, and the reset releases the lock.
                }
            }

            await _context.Database.CloseConnectionAsync();
        }
    }

    private async Task<object?> ExecuteScalarAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = _context.Database.GetDbConnection().CreateCommand();
        command.Transaction = _context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }

        return await command.ExecuteScalarAsync();
    }
}

/// <summary>
/// A named lock for a PAM write. A write takes its locks in the sequence of <see cref="Order"/>.
/// A PamAccess name is the same text that the stored procedures give to sp_getapplock. PamCipher takes the place of the
/// procedure's range lock on the live leases of the item.
/// </summary>
internal sealed record PamLockKey(int Order, string Name)
{
    /// <summary>Submit and activation for one requester and one item.</summary>
    public static PamLockKey Access(Guid requesterId, Guid cipherId)
        => new(0, $"PamAccess:{Text(requesterId)}:{Text(cipherId)}");

    /// <summary>Activation with one active lease for each item.</summary>
    public static PamLockKey Cipher(Guid cipherId) => new(1, $"PamCipher:{Text(cipherId)}");

    /// <summary>The first 8 bytes of SHA-256 over the UTF-8 name, read as a big-endian Int64.</summary>
    public long PostgresKey => BinaryPrimitives.ReadInt64BigEndian(SHA256.HashData(Encoding.UTF8.GetBytes(Name)));

    /// <summary>
    /// "bwpam:" and the first 32 upper-case hex characters of SHA-256 over the UTF-8 text "{database}/{Name}".
    /// </summary>
    /// <remarks>
    /// A GET_LOCK name applies to the whole server, so the hash includes the database name. MySQL accepts a name of
    /// 64 characters or fewer, so the name is a hash of 38 characters.
    /// </remarks>
    public string MySqlName(string database)
        => "bwpam:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{database}/{Name}")))[..32];

    // T-SQL CONCAT writes a uniqueidentifier in upper case, and sp_getapplock compares names as binary values.
    private static string Text(Guid id) => id.ToString("D").ToUpperInvariant();
}
