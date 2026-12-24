using System.Buffers.Binary;
using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Bit.Core.Enums;
using Bit.Infrastructure.EntityFramework.Repositories;
using Bit.Pam.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MySqlConnector;
using Npgsql;
using Xunit;

namespace Bit.Infrastructure.IntegrationTest.Pam.Repositories;

/// <summary>
/// Watches one repository call. It counts the EF transactions that the call starts. A call with no abort and no retry
/// starts one transaction. It can also stop each commit of the call until the test opens the gate.
/// </summary>
internal sealed class PamWriteProbe
{
    private static readonly AsyncLocal<PamWriteProbe?> _current = new();
    private static readonly IInterceptor _interceptor = new CommitGateInterceptor();

    /// <summary>A paused call commits only after the test opens the gate, so the free call gets a long limit.</summary>
    private static readonly TimeSpan _callTimeout = TimeSpan.FromSeconds(15);

    private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _commitReached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _transactionsStarted;

    /// <param name="pauseBeforeCommit">
    /// Each commit of the call waits until <see cref="OpenGate"/>. After that, no commit waits.
    /// </param>
    public PamWriteProbe(bool pauseBeforeCommit = false)
    {
        if (!pauseBeforeCommit)
        {
            _gate.SetResult();
        }
    }

    public int TransactionsStarted => Volatile.Read(ref _transactionsStarted);

    /// <summary>Completes when the call is about to commit, with all its locks held.</summary>
    public Task CommitReached => _commitReached.Task;

    public void OpenGate() => _gate.TrySetResult();

    public Task<T> RunAsync<T>(Func<Task<T>> call) => Task.Run(() =>
    {
        _current.Value = this;
        return call();
    });

    /// <summary>On an EF database, each call started exactly one transaction, so it did not abort or run again.</summary>
    public static void AssertOneAttemptEach(Database database, params PamWriteProbe[] probes)
    {
        if (database.Type != SupportedDatabaseProviders.SqlServer || database.UseEf)
        {
            Assert.All(probes, probe => Assert.Equal(1, probe.TransactionsStarted));
        }
    }

    /// <summary>
    /// Call A stops before its commit with all its locks held. Call B, for other keys, must return
    /// <paramref name="success"/> while A waits. Then A must return <paramref name="success"/> too. Neither call may
    /// abort.
    /// </summary>
    public static async Task AssertUnrelatedCallsDoNotInterfereAsync<T>(Database database, T success,
        Func<Task<T>> first, Func<Task<T>> second)
    {
        // On SQL Server, Read Committed reads take shared locks, so a plain read of B can wait on a row of the paused A.
        // That is a short wait in production, but here A never commits. Dapper also does not use the EF commit gate.
        Assert.SkipWhen(database.Type == SupportedDatabaseProviders.SqlServer,
            "SQL Server Read Committed reads wait on row locks, and Dapper does not use the EF commit gate.");

        var paused = new PamWriteProbe(pauseBeforeCommit: true);
        var free = new PamWriteProbe();
        var pausedCall = paused.RunAsync(first);
        try
        {
            // A call that fails before its commit shows its own error here.
            await Task.WhenAny(paused.CommitReached, pausedCall).WaitAsync(_callTimeout);
            if (pausedCall.IsCompleted)
            {
                await pausedCall;
            }

            Assert.Equal(success, await free.RunAsync(second).WaitAsync(_callTimeout));
        }
        finally
        {
            paused.OpenGate();
        }

        Assert.Equal(success, await pausedCall.WaitAsync(_callTimeout));
        AssertOneAttemptEach(database, paused, free);
    }

    /// <summary>
    /// Adds the probe interceptor to the EF options. AddDbContext keeps the first options registration, so this wraps
    /// that registration.
    /// </summary>
    public static void AddInterceptor(IServiceCollection services)
    {
        var registered = services.Single(d => d.ServiceType == typeof(DbContextOptions<DatabaseContext>));
        services.Replace(ServiceDescriptor.Describe(typeof(DbContextOptions<DatabaseContext>),
            provider => new DbContextOptionsBuilder<DatabaseContext>(
                    (DbContextOptions<DatabaseContext>)registered.ImplementationFactory!(provider))
                .AddInterceptors(_interceptor)
                .Options,
            registered.Lifetime));
    }

    private sealed class CommitGateInterceptor : DbTransactionInterceptor
    {
        public override ValueTask<DbTransaction> TransactionStartedAsync(DbConnection connection,
            TransactionEndEventData eventData, DbTransaction result, CancellationToken cancellationToken = default)
        {
            if (_current.Value is { } probe)
            {
                Interlocked.Increment(ref probe._transactionsStarted);
            }

            return ValueTask.FromResult(result);
        }

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (_current.Value is { } probe)
            {
                probe._commitReached.TrySetResult();
                await probe._gate.Task;
            }

            return result;
        }
    }
}

/// <summary>
/// Holds PamAccess:{RequesterId}:{CipherId} or PamCipher:{CipherId} in an uncommitted transaction on its own
/// connection, as HeldRequestRow holds a row. The lock name comes from the documented formula, not from PamLockKey, so
/// this helper also checks that formula. On SQL Server the applock has the plain name that the stored procedures use,
/// so the helper works against Dapper and EF.
/// </summary>
internal sealed class HeldNamedLock : IAsyncDisposable
{
    private readonly SupportedDatabaseProviders _provider;
    private readonly DbConnection _connection;
    private readonly DbTransaction _transaction;
    private string? _mySqlName;
    private bool _committed;

    private HeldNamedLock(SupportedDatabaseProviders provider, DbConnection connection, DbTransaction transaction)
    {
        _provider = provider;
        _connection = connection;
        _transaction = transaction;
    }

    public static Task<HeldNamedLock> AccessAsync(Database database, Guid requesterId, Guid cipherId)
        => HoldAsync(database,
            $"PamAccess:{requesterId.ToString().ToUpperInvariant()}:{cipherId.ToString().ToUpperInvariant()}");

    public static Task<HeldNamedLock> CipherAsync(Database database, Guid cipherId)
        => HoldAsync(database, $"PamCipher:{cipherId.ToString().ToUpperInvariant()}");

    private static async Task<HeldNamedLock> HoldAsync(Database database, string name)
    {
        DbConnection connection = database.Type switch
        {
            SupportedDatabaseProviders.SqlServer => new SqlConnection(database.ConnectionString),
            SupportedDatabaseProviders.Postgres => new NpgsqlConnection(database.ConnectionString),
            SupportedDatabaseProviders.MySql => new MySqlConnection(database.ConnectionString),
            _ => throw new NotSupportedException($"No named lock on {database.Type}."),
        };
        await connection.OpenAsync();
        var held = new HeldNamedLock(database.Type, connection, await connection.BeginTransactionAsync());
        switch (database.Type)
        {
            case SupportedDatabaseProviders.Postgres:
                var key = BinaryPrimitives.ReadInt64BigEndian(SHA256.HashData(Encoding.UTF8.GetBytes(name)));
                await held.ScalarAsync("SELECT pg_advisory_xact_lock(@Key)", ("@Key", key));
                break;
            case SupportedDatabaseProviders.MySql:
                var mySqlName = "bwpam:" + Convert.ToHexString(
                    SHA256.HashData(Encoding.UTF8.GetBytes($"{connection.Database}/{name}")))[..32];
                Assert.Equal(1L, Convert.ToInt64(
                    await held.ScalarAsync("SELECT GET_LOCK(@Name, 10)", ("@Name", mySqlName)),
                    CultureInfo.InvariantCulture));
                held._mySqlName = mySqlName;
                break;
            default:
                var result = Convert.ToInt32(await held.ScalarAsync(
                    "DECLARE @Result INT; " +
                    "EXEC @Result = sp_getapplock @Resource = @Name, @LockMode = 'Exclusive', " +
                    "@LockOwner = 'Transaction', @LockTimeout = 10000; " +
                    "SELECT @Result;",
                    ("@Name", name)), CultureInfo.InvariantCulture);
                Assert.True(result >= 0, $"sp_getapplock returned {result}.");
                break;
        }

        return held;
    }

    /// <summary>Inserts the request inside the held, uncommitted transaction.</summary>
    public Task InsertRequestAsync(AccessRequest request)
        => ScalarAsync(
            $"INSERT INTO {Table("AccessRequest")} (" +
            $"{Name("Id")}, {Name("OrganizationId")}, {Name("CollectionId")}, {Name("CipherId")}, " +
            $"{Name("RequesterId")}, {Name("NotBefore")}, {Name("NotAfter")}, {Name("Reason")}, {Name("Action")}, " +
            $"{Name("CreationDate")}) " +
            "VALUES (@Id, @OrganizationId, @CollectionId, @CipherId, @RequesterId, @NotBefore, @NotAfter, @Reason, " +
            "@Action, @CreationDate)",
            ("@Id", request.Id),
            ("@OrganizationId", request.OrganizationId),
            ("@CollectionId", request.CollectionId),
            ("@CipherId", request.CipherId),
            ("@RequesterId", request.RequesterId),
            ("@NotBefore", request.NotBefore),
            ("@NotAfter", request.NotAfter),
            ("@Reason", request.Reason!),
            ("@Action", (byte)request.Action),
            ("@CreationDate", request.CreationDate));

    /// <summary>Inserts the live lease inside the held, uncommitted transaction.</summary>
    public Task InsertLeaseAsync(AccessLease lease)
        => ScalarAsync(
            $"INSERT INTO {Table("AccessLease")} (" +
            $"{Name("Id")}, {Name("AccessRequestId")}, {Name("OrganizationId")}, {Name("CollectionId")}, " +
            $"{Name("CipherId")}, {Name("RequesterId")}, {Name("Action")}, {Name("NotBefore")}, {Name("NotAfter")}, " +
            $"{Name("CreationDate")}) " +
            "VALUES (@Id, @AccessRequestId, @OrganizationId, @CollectionId, @CipherId, @RequesterId, 0, @NotBefore, " +
            "@NotAfter, @CreationDate)",
            ("@Id", lease.Id),
            ("@AccessRequestId", lease.AccessRequestId),
            ("@OrganizationId", lease.OrganizationId),
            ("@CollectionId", lease.CollectionId),
            ("@CipherId", lease.CipherId),
            ("@RequesterId", lease.RequesterId),
            ("@NotBefore", lease.NotBefore),
            ("@NotAfter", lease.NotAfter),
            ("@CreationDate", lease.CreationDate));

    /// <summary>Commits, then releases the MySQL lock, in the same sequence as PamWriteTransaction.</summary>
    public async Task CommitAsync()
    {
        await _transaction.CommitAsync();
        _committed = true;
        await ReleaseMySqlLockAsync();
    }

    public async ValueTask DisposeAsync()
    {
        // A rollback after a failure stops an abandoned lock from blocking the rest of the run.
        if (!_committed)
        {
            await _transaction.RollbackAsync();
        }

        // The pool keeps the session, and a GET_LOCK lock stays with the session, so release it before the close.
        await ReleaseMySqlLockAsync();
        await _transaction.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private async Task ReleaseMySqlLockAsync()
    {
        if (_mySqlName is not null)
        {
            await using var command = _connection.CreateCommand();
            command.CommandText = "DO RELEASE_LOCK(@Name)";
            command.AddParameter("@Name", _mySqlName);
            await command.ExecuteNonQueryAsync();
            _mySqlName = null;
        }
    }

    private async Task<object?> ScalarAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = _connection.CreateCommand();
        command.Transaction = _transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.AddParameter(name, value);
        }

        return await command.ExecuteScalarAsync();
    }

    private string Table(string name)
        => _provider == SupportedDatabaseProviders.SqlServer ? $"[dbo].[{name}]" : Name(name);

    private string Name(string name) => _provider switch
    {
        SupportedDatabaseProviders.SqlServer => $"[{name}]",
        SupportedDatabaseProviders.MySql => $"`{name}`",
        _ => $"\"{name}\"",
    };
}

/// <summary>
/// Holds the AccessLease row's write lock in an uncommitted transaction, as an in-flight extension does. Raw SQL,
/// since no repository keeps one transaction open across the counterparty's run.
/// </summary>
internal sealed class HeldLeaseRow : IAsyncDisposable
{
    private readonly SupportedDatabaseProviders _provider;
    private readonly DbConnection _connection;
    private readonly DbTransaction _transaction;
    private readonly Guid _leaseId;
    private bool _committed;

    private HeldLeaseRow(SupportedDatabaseProviders provider, DbConnection connection,
        DbTransaction transaction, Guid leaseId)
    {
        _provider = provider;
        _connection = connection;
        _transaction = transaction;
        _leaseId = leaseId;
    }

    public static async Task<HeldLeaseRow> ClaimAsync(Database database, Guid leaseId)
    {
        var connection = Connect(database);
        await connection.OpenAsync();
        var transaction = await connection.BeginTransactionAsync();
        var held = new HeldLeaseRow(database.Type, connection, transaction, leaseId);

        // Mirrors the no-op UPDATE that ClaimLeaseRowAsync uses to take the row.
        await held.ExecuteAsync(
            $"UPDATE {held.Table("AccessLease")} SET {held.Name("Action")} = {held.Name("Action")} " +
            $"WHERE {held.Name("Id")} = @LeaseId");
        return held;
    }

    /// <summary>Records the extension and moves the lease's end, as an applied extension does.</summary>
    public async Task ApplyExtensionAsync(AccessRequest extension, DateTime now)
    {
        await ExecuteAsync(
            $"INSERT INTO {Table("AccessRequest")} (" +
            $"{Name("Id")}, {Name("ExtensionOfLeaseId")}, {Name("OrganizationId")}, {Name("CollectionId")}, " +
            $"{Name("CipherId")}, {Name("RequesterId")}, {Name("NotBefore")}, {Name("NotAfter")}, " +
            $"{Name("Reason")}, {Name("Action")}, {Name("CreationDate")}, {Name("ActionDate")}, {Name("RuleId")}) " +
            "VALUES (@Id, @LeaseId, @OrganizationId, @CollectionId, @CipherId, @RequesterId, @NotBefore, " +
            "@NotAfter, @Reason, 1, @Now, @Now, NULL)",
            ("@Id", extension.Id),
            ("@OrganizationId", extension.OrganizationId),
            ("@CollectionId", extension.CollectionId),
            ("@CipherId", extension.CipherId),
            ("@RequesterId", extension.RequesterId),
            ("@NotBefore", extension.NotBefore),
            ("@NotAfter", extension.NotAfter),
            ("@Reason", extension.Reason!),
            ("@Now", now));

        await ExecuteAsync(
            $"UPDATE {Table("AccessLease")} SET {Name("NotAfter")} = @NotAfter WHERE {Name("Id")} = @LeaseId",
            ("@NotAfter", extension.NotAfter));
    }

    public async Task CommitAsync()
    {
        await _transaction.CommitAsync();
        _committed = true;
    }

    public async ValueTask DisposeAsync()
    {
        // Rolls back on failure so an abandoned lock doesn't hang the rest of the run.
        if (!_committed)
        {
            await _transaction.RollbackAsync();
        }

        await _transaction.DisposeAsync();
        await _connection.DisposeAsync();
    }

    private async Task ExecuteAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = _connection.CreateCommand();
        command.Transaction = _transaction;
        command.CommandText = sql;
        command.AddParameter("@LeaseId", _leaseId);
        foreach (var (name, value) in parameters)
        {
            command.AddParameter(name, value);
        }

        await command.ExecuteNonQueryAsync();
    }

    private string Table(string name)
        => _provider == SupportedDatabaseProviders.SqlServer ? $"[dbo].[{name}]" : Name(name);

    private string Name(string name) => _provider switch
    {
        SupportedDatabaseProviders.SqlServer => $"[{name}]",
        SupportedDatabaseProviders.MySql => $"`{name}`",
        _ => $"\"{name}\"",
    };

    private static DbConnection Connect(Database database) => database.Type switch
    {
        SupportedDatabaseProviders.SqlServer => new SqlConnection(database.ConnectionString),
        SupportedDatabaseProviders.Postgres => new NpgsqlConnection(database.ConnectionString),
        SupportedDatabaseProviders.MySql => new MySqlConnection(database.ConnectionString),
        _ => throw new NotSupportedException($"No held-row connection for {database.Type}."),
    };
}
