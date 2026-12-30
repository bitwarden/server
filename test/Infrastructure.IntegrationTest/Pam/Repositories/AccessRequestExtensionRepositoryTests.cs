using System.Data.Common;
using AutoMapper;
using Bit.Core.Enums;
using Bit.Core.Repositories;
using Bit.Core.Utilities;
using Bit.Infrastructure.EntityFramework.Repositories;
using Bit.Infrastructure.IntegrationTest.AdminConsole;
using Bit.Infrastructure.IntegrationTest.Comparers;
using Bit.Pam.Entities;
using Bit.Pam.Enums;
using Bit.Pam.Repositories;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;
using Npgsql;
using Xunit;
using EfAccessLease = Bit.Infrastructure.EntityFramework.Pam.Models.AccessLease;

namespace Bit.Infrastructure.IntegrationTest.Pam.Repositories;

public class AccessRequestExtensionRepositoryTests
{
    /// <summary>Recorded on the automatic Deny when the parent lease has ended.</summary>
    private const string _leaseEndedComment = "The lease being extended has ended";

    private const int _contenders = 8;

    private const string _sqliteSkipReason =
        "SQLite serializes every writer at the database level, so this race cannot occur there.";

    private const string _sqliteHeldRowSkipReason =
        "SQLite cannot express the setup: a second connection's write against a held transaction fails outright " +
        "with SQLITE_BUSY instead of waiting on the row.";

    /// <summary>Long enough that a passing run isn't luck, well under every provider's lock wait timeout.</summary>
    private static readonly TimeSpan _blockedGrace = TimeSpan.FromSeconds(2);

    [DatabaseTheory, DatabaseData]
    public async Task CreateApprovedExtensionAsync_ExtendsLeaseInPlaceAndRecordsRequest(
        Database database,
        IServiceProvider services,
        IOrganizationRepository organizationRepository,
        ICollectionRepository collectionRepository,
        IAccessRequestRepository accessRequestRepository,
        IAccessLeaseRepository accessLeaseRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var collection = await collectionRepository.CreateTestCollectionAsync(organization);
        var now = DateTime.UtcNow;
        var requesterId = Guid.NewGuid();

        var lease = await CreateActiveLeaseAsync(database, services,
            accessRequestRepository, accessLeaseRepository, organization.Id, collection.Id, requesterId, now);
        var newNotAfter = lease.NotAfter.AddHours(1);
        var decision = BuildAutoDecision(now);
        decision.ConditionKind = AccessConditionKind.IpAllowlist;
        var extension = BuildExtension(lease, newNotAfter, now);

        var outcome = await accessRequestRepository.CreateApprovedExtensionAsync(
            extension, decision, now, _leaseEndedComment);

        Assert.Equal(AccessLeaseExtendOutcome.Extended, outcome);
        Assert.Equal(AccessConditionKind.IpAllowlist,
            await ReadConditionKindAsync(database, services, extension.Id));

        var updatedLease = await accessLeaseRepository.GetByIdAsync(lease.Id);
        Assert.NotNull(updatedLease);
        // Lax, since Dapper binds DateTime as DbType.DateTime (3.33 ms) on MSSQL and EF providers store microseconds.
        Assert.Equal(newNotAfter, updatedLease!.NotAfter, LaxDateTimeComparer.Default);
        Assert.Equal(AccessLeaseAction.None, updatedLease.Action);

        Assert.Equal(1, await accessRequestRepository.CountExtensionsByLeaseIdAsync(lease.Id));

        // An approved extension produces no lease of its own, so it must not surface as a startable approval.
        Assert.Null(await accessRequestRepository.GetActiveApprovedByRequesterIdCipherIdAsync(
            requesterId, lease.CipherId, now));
    }

    [DatabaseTheory, DatabaseData]
    public async Task CreateApprovedExtensionAsync_SecondExtension_ReturnsAlreadyExtended(
        Database database,
        IServiceProvider services,
        IOrganizationRepository organizationRepository,
        ICollectionRepository collectionRepository,
        IAccessRequestRepository accessRequestRepository,
        IAccessLeaseRepository accessLeaseRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var collection = await collectionRepository.CreateTestCollectionAsync(organization);
        var now = DateTime.UtcNow;
        var requesterId = Guid.NewGuid();

        var lease = await CreateActiveLeaseAsync(database, services,
            accessRequestRepository, accessLeaseRepository, organization.Id, collection.Id, requesterId, now);

        var firstNotAfter = lease.NotAfter.AddHours(1);
        Assert.Equal(AccessLeaseExtendOutcome.Extended, await accessRequestRepository.CreateApprovedExtensionAsync(
            BuildExtension(lease, firstNotAfter, now), BuildAutoDecision(now), now, _leaseEndedComment));

        var rejected = await accessRequestRepository.CreateApprovedExtensionAsync(
            BuildExtension(lease, firstNotAfter.AddHours(1), now), BuildAutoDecision(now), now, _leaseEndedComment);

        Assert.Equal(AccessLeaseExtendOutcome.AlreadyExtended, rejected);
        Assert.Equal(1, await accessRequestRepository.CountExtensionsByLeaseIdAsync(lease.Id));
        var updatedLease = await accessLeaseRepository.GetByIdAsync(lease.Id);
        Assert.Equal(firstNotAfter, updatedLease!.NotAfter, LaxDateTimeComparer.Default);
    }

    [DatabaseTheory, DatabaseData]
    public async Task CreateApprovedExtensionAsync_LeaseNotActive_RecordsDeniedExtensionAndLeavesLeaseAlone(
        Database database,
        IServiceProvider services,
        IOrganizationRepository organizationRepository,
        ICollectionRepository collectionRepository,
        IAccessRequestRepository accessRequestRepository,
        IAccessLeaseRepository accessLeaseRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var collection = await collectionRepository.CreateTestCollectionAsync(organization);
        var now = DateTime.UtcNow;
        var requesterId = Guid.NewGuid();

        var lease = await CreateActiveLeaseAsync(database, services,
            accessRequestRepository, accessLeaseRepository, organization.Id, collection.Id, requesterId, now);
        await accessLeaseRepository.RevokeAsync(lease, AccessLeaseAction.Revoked, BuildHumanDecision(lease.AccessRequestId, now), now);

        var newNotAfter = lease.NotAfter.AddHours(1);
        var extension = BuildExtension(lease, newNotAfter, now);
        var outcome = await accessRequestRepository.CreateApprovedExtensionAsync(
            extension, BuildAutoDecision(now), now, _leaseEndedComment);

        Assert.Equal(AccessLeaseExtendOutcome.LeaseNotActive, outcome);

        var denied = await accessRequestRepository.GetDetailsByIdAsync(extension.Id, now);
        Assert.NotNull(denied);
        Assert.Equal(AccessRequestStatus.Denied, denied!.Status);
        Assert.Equal(lease.Id, denied.ExtensionOfLeaseId);
        Assert.Equal(newNotAfter, denied.NotAfter, LaxDateTimeComparer.Default);
        Assert.NotNull(denied.ActionDate);
        var decision = Assert.Single(denied.Decisions);
        Assert.Equal(AccessDeciderKind.Automatic, decision.DeciderKind);
        Assert.Equal(AccessDecisionVerdict.Deny, decision.Verdict);
        Assert.Equal(_leaseEndedComment, decision.Comment);
        Assert.Null(decision.ApproverId);

        var untouched = await accessLeaseRepository.GetByIdAsync(lease.Id);
        Assert.NotNull(untouched);
        Assert.Equal(lease.NotAfter, untouched!.NotAfter, LaxDateTimeComparer.Default);
    }

    [DatabaseTheory, DatabaseData]
    public async Task CountExtensionsByLeaseIdAsync_CountsOnlyThatLease(
        Database database,
        IServiceProvider services,
        IOrganizationRepository organizationRepository,
        ICollectionRepository collectionRepository,
        IAccessRequestRepository accessRequestRepository,
        IAccessLeaseRepository accessLeaseRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var collection = await collectionRepository.CreateTestCollectionAsync(organization);
        var now = DateTime.UtcNow;

        var leaseA = await CreateActiveLeaseAsync(database, services,
            accessRequestRepository, accessLeaseRepository, organization.Id, collection.Id, Guid.NewGuid(), now);
        var leaseB = await CreateActiveLeaseAsync(database, services,
            accessRequestRepository, accessLeaseRepository, organization.Id, collection.Id, Guid.NewGuid(), now);

        await accessRequestRepository.CreateApprovedExtensionAsync(
            BuildExtension(leaseA, leaseA.NotAfter.AddHours(1), now), BuildAutoDecision(now), now, _leaseEndedComment);

        Assert.Equal(1, await accessRequestRepository.CountExtensionsByLeaseIdAsync(leaseA.Id));
        Assert.Equal(0, await accessRequestRepository.CountExtensionsByLeaseIdAsync(leaseB.Id));
    }

    /// <summary>
    /// Holds the lease row the way an in-flight extension does, so the race is deterministic rather than left to
    /// Task.WhenAll timing. Without the lease claim, the guards read before the holder commits, see no extension, and
    /// a second extension is written once the holder releases the row.
    /// </summary>
    [DatabaseTheory, DatabaseData]
    public async Task CreateApprovedExtensionAsync_WhileAnotherExtensionHoldsTheLeaseRow_WaitsThenReturnsAlreadyExtended(
        Database database,
        IServiceProvider services,
        IOrganizationRepository organizationRepository,
        ICollectionRepository collectionRepository,
        IAccessRequestRepository accessRequestRepository,
        IAccessLeaseRepository accessLeaseRepository)
    {
        Assert.SkipWhen(database.Type == SupportedDatabaseProviders.Sqlite, _sqliteHeldRowSkipReason);

        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var collection = await collectionRepository.CreateTestCollectionAsync(organization);
        var now = DateTime.UtcNow;

        var lease = await CreateActiveLeaseAsync(database, services,
            accessRequestRepository, accessLeaseRepository, organization.Id, collection.Id, Guid.NewGuid(), now);

        // Simulates the winning extension mid-flight: lease claimed, extension written, end moved, not committed.
        var winner = BuildExtension(lease, lease.NotAfter.AddHours(1), now);
        await using var held = await HeldLeaseRow.ClaimAsync(database, lease.Id);
        await held.ApplyExtensionAsync(winner, now);

        var loser = Task.Run(() => accessRequestRepository.CreateApprovedExtensionAsync(
            BuildExtension(lease, lease.NotAfter.AddHours(2), now), BuildAutoDecision(now), now, _leaseEndedComment));

        Assert.True(loser != await Task.WhenAny(loser, Task.Delay(_blockedGrace)),
            "The extension ran to completion while another extension held the lease row, so it never waited on it.");

        await held.CommitAsync();

        Assert.Equal(AccessLeaseExtendOutcome.AlreadyExtended, await loser);
        Assert.Equal(1, await accessRequestRepository.CountExtensionsByLeaseIdAsync(lease.Id));
        var settled = await accessLeaseRepository.GetByIdAsync(lease.Id);
        Assert.Equal(winner.NotAfter, settled!.NotAfter, LaxDateTimeComparer.Default);
    }

    [DatabaseTheory, DatabaseData]
    public async Task CreateApprovedExtensionAsync_ConcurrentExtensionsOfDifferentLeases_AllExtend(
        Database database,
        IServiceProvider services,
        IOrganizationRepository organizationRepository,
        ICollectionRepository collectionRepository,
        IAccessRequestRepository accessRequestRepository,
        IAccessLeaseRepository accessLeaseRepository)
    {
        Assert.SkipWhen(database.Type == SupportedDatabaseProviders.Sqlite, _sqliteSkipReason);

        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var collection = await collectionRepository.CreateTestCollectionAsync(organization);
        var now = DateTime.UtcNow;

        var leases = new List<AccessLease>();
        for (var i = 0; i < _contenders; i++)
        {
            leases.Add(await CreateActiveLeaseAsync(database, services,
                accessRequestRepository, accessLeaseRepository, organization.Id, collection.Id, Guid.NewGuid(), now));
        }

        // Each extension locks only its own lease, so none may wait on or abort another.
        var outcomes = await Task.WhenAll(leases.Select(lease => Task.Run(() =>
            accessRequestRepository.CreateApprovedExtensionAsync(
                BuildExtension(lease, lease.NotAfter.AddHours(1), now), BuildAutoDecision(now), now,
                _leaseEndedComment))));

        Assert.All(outcomes, o => Assert.Equal(AccessLeaseExtendOutcome.Extended, o));
        foreach (var lease in leases)
        {
            Assert.Equal(1, await accessRequestRepository.CountExtensionsByLeaseIdAsync(lease.Id));
        }
    }

    /// <summary>Reads the decision's condition kind out of band; no repository read returns it.</summary>
    private static async Task<AccessConditionKind?> ReadConditionKindAsync(
        Database database, IServiceProvider services, Guid accessRequestId)
    {
        if (database.Type == SupportedDatabaseProviders.SqlServer && !database.UseEf)
        {
            await using var connection = new SqlConnection(database.ConnectionString);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT [ConditionKind] FROM [dbo].[AccessDecision] WHERE [AccessRequestId] = @AccessRequestId";
            command.Parameters.AddWithValue("@AccessRequestId", accessRequestId);
            var value = await command.ExecuteScalarAsync();
            return value is null or DBNull ? null : (AccessConditionKind)Convert.ToByte(value);
        }

        using var scope = services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DatabaseContext>();
        return await dbContext.AccessDecisions
            .AsNoTracking()
            .Where(d => d.AccessRequestId == accessRequestId)
            .Select(d => d.ConditionKind)
            .SingleAsync();
    }

    /// <summary>
    /// Seeds an approved request and its live lease. On EF the lease row is inserted directly: the mint's guards run
    /// Serializable there and can abort against unrelated concurrent tests, which says nothing about extensions. The
    /// mint keeps its own coverage, and the tests below that exercise it still call it directly.
    /// </summary>
    private static async Task<AccessLease> CreateActiveLeaseAsync(
        Database database, IServiceProvider services,
        IAccessRequestRepository accessRequestRepository, IAccessLeaseRepository accessLeaseRepository,
        Guid organizationId, Guid collectionId, Guid requesterId, DateTime now)
    {
        var approved = await accessRequestRepository.CreateAsync(new AccessRequest
        {
            OrganizationId = organizationId,
            CollectionId = collectionId,
            CipherId = Guid.NewGuid(),
            RequesterId = requesterId,
            NotBefore = now.AddMinutes(-5),
            NotAfter = now.AddHours(1),
            Reason = "audit",
            Action = AccessRequestAction.Approved,
            CreationDate = now,
            ActionDate = now,
        });

        var lease = new AccessLease
        {
            Id = CombGuid.Generate(),
            AccessRequestId = approved.Id,
            OrganizationId = approved.OrganizationId,
            CollectionId = approved.CollectionId,
            CipherId = approved.CipherId,
            RequesterId = approved.RequesterId,
            Action = AccessLeaseAction.None,
            // The mint starts a lease at activation, so the seeded row matches what it would store.
            NotBefore = now,
            NotAfter = approved.NotAfter,
            CreationDate = now,
        };

        if (database.Type == SupportedDatabaseProviders.SqlServer && !database.UseEf)
        {
            Assert.Equal(AccessLeaseMintOutcome.Minted,
                await accessLeaseRepository.CreateFromApprovedRequestAsync(lease, now, false));
            return lease;
        }

        using var scope = services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DatabaseContext>();
        var mapper = scope.ServiceProvider.GetRequiredService<IMapper>();
        await dbContext.AccessLeases.AddAsync(mapper.Map<EfAccessLease>(lease));
        await dbContext.SaveChangesAsync();
        return lease;
    }

    [DatabaseTheory, DatabaseData]
    public async Task CreateFromApprovedRequestAsync_ExtensionRequest_PreconditionFailedAndMintsNothing(
        Database database,
        IServiceProvider services,
        IOrganizationRepository organizationRepository,
        ICollectionRepository collectionRepository,
        IAccessRequestRepository accessRequestRepository,
        IAccessLeaseRepository accessLeaseRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var collection = await collectionRepository.CreateTestCollectionAsync(organization);
        var now = DateTime.UtcNow;
        var requesterId = Guid.NewGuid();

        var lease = await CreateActiveLeaseAsync(database, services,
            accessRequestRepository, accessLeaseRepository, organization.Id, collection.Id, requesterId, now);
        var newNotAfter = lease.NotAfter.AddHours(1);
        var extension = BuildExtension(lease, newNotAfter, now);
        Assert.Equal(AccessLeaseExtendOutcome.Extended,
            await accessRequestRepository.CreateApprovedExtensionAsync(extension, BuildAutoDecision(now), now, _leaseEndedComment));

        // Every other precondition holds here; only ExtensionOfLeaseId refuses the mint.
        var duringExtension = lease.NotAfter.AddMinutes(1);

        Assert.Equal(AccessLeaseMintOutcome.PreconditionFailed,
            await accessLeaseRepository.CreateFromApprovedRequestAsync(
                BuildLeaseFor(extension, duringExtension), duringExtension, false));

        Assert.Null(await accessLeaseRepository.GetByAccessRequestIdAsync(extension.Id));
        var parent = await accessLeaseRepository.GetByIdAsync(lease.Id);
        Assert.NotNull(parent);
        Assert.Equal(AccessLeaseAction.None, parent!.Action);
    }

    [DatabaseTheory, DatabaseData]
    public async Task CreateFromApprovedRequestAsync_ExtensionRequest_ParentRevoked_StillMintsNothing(
        Database database,
        IServiceProvider services,
        IOrganizationRepository organizationRepository,
        ICollectionRepository collectionRepository,
        IAccessRequestRepository accessRequestRepository,
        IAccessLeaseRepository accessLeaseRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        var collection = await collectionRepository.CreateTestCollectionAsync(organization);
        var now = DateTime.UtcNow;
        var requesterId = Guid.NewGuid();

        var lease = await CreateActiveLeaseAsync(database, services,
            accessRequestRepository, accessLeaseRepository, organization.Id, collection.Id, requesterId, now);
        var extension = BuildExtension(lease, lease.NotAfter.AddHours(1), now);
        Assert.Equal(AccessLeaseExtendOutcome.Extended,
            await accessRequestRepository.CreateApprovedExtensionAsync(extension, BuildAutoDecision(now), now, _leaseEndedComment));

        // Revoking the parent clears the singleton guard, so only the extension predicate can refuse.
        var duringExtension = lease.NotAfter.AddMinutes(1);
        await accessLeaseRepository.RevokeAsync(
            lease, AccessLeaseAction.Revoked, BuildHumanDecision(lease.AccessRequestId, duringExtension),
            duringExtension);

        Assert.Equal(AccessLeaseMintOutcome.PreconditionFailed,
            await accessLeaseRepository.CreateFromApprovedRequestAsync(
                BuildLeaseFor(extension, duringExtension), duringExtension, true));

        Assert.Null(await accessLeaseRepository.GetByAccessRequestIdAsync(extension.Id));
    }

    private static AccessLease BuildLeaseFor(AccessRequest request, DateTime now)
        => new()
        {
            Id = CombGuid.Generate(),
            AccessRequestId = request.Id,
            OrganizationId = request.OrganizationId,
            CollectionId = request.CollectionId,
            CipherId = request.CipherId,
            RequesterId = request.RequesterId,
            Action = AccessLeaseAction.None,
            NotBefore = request.NotBefore,
            NotAfter = request.NotAfter,
            CreationDate = now,
        };

    private static AccessRequest BuildExtension(AccessLease lease, DateTime newNotAfter, DateTime now)
    {
        var extension = new AccessRequest
        {
            ExtensionOfLeaseId = lease.Id,
            OrganizationId = lease.OrganizationId,
            CollectionId = lease.CollectionId,
            CipherId = lease.CipherId,
            RequesterId = lease.RequesterId,
            NotBefore = lease.NotAfter,
            NotAfter = newNotAfter,
            Reason = "need more time",
            Action = AccessRequestAction.Approved,
            CreationDate = now,
            ActionDate = now,
        };
        extension.SetNewId();
        return extension;
    }

    private static AccessDecision BuildAutoDecision(DateTime now)
    {
        var decision = new AccessDecision
        {
            DeciderKind = AccessDeciderKind.Automatic,
            Verdict = AccessDecisionVerdict.Approve,
            CreationDate = now,
        };
        decision.SetNewId();
        return decision;
    }

    private static AccessDecision BuildHumanDecision(Guid accessRequestId, DateTime now)
    {
        var decision = new AccessDecision
        {
            AccessRequestId = accessRequestId,
            DeciderKind = AccessDeciderKind.Human,
            ApproverId = Guid.NewGuid(),
            Verdict = AccessDecisionVerdict.Deny,
            CreationDate = now,
        };
        decision.SetNewId();
        return decision;
    }

    /// <summary>
    /// Holds the AccessLease row's write lock in an uncommitted transaction, as an in-flight extension does. Raw SQL,
    /// since no repository keeps one transaction open across the counterparty's run.
    /// </summary>
    private sealed class HeldLeaseRow : IAsyncDisposable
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
}
