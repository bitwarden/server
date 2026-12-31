using AutoMapper;
using Bit.Infrastructure.EntityFramework.Repositories;
using Bit.Pam.Entities;
using Bit.Pam.Enums;
using Bit.Pam.Models;
using Bit.Pam.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using CoreEntity = Bit.Pam.Entities.AccessLease;
using EfDecision = Bit.Infrastructure.EntityFramework.Pam.Models.AccessDecision;
using EfModel = Bit.Infrastructure.EntityFramework.Pam.Models.AccessLease;
using EfPendingAccessEnd = Bit.Infrastructure.EntityFramework.Pam.Models.PamPendingAccessEnd;

#nullable enable

namespace Bit.Infrastructure.EntityFramework.Pam.Repositories;

public class AccessLeaseRepository : Repository<CoreEntity, EfModel, Guid>, IAccessLeaseRepository
{
    public AccessLeaseRepository(IServiceScopeFactory serviceScopeFactory, IMapper mapper)
        : base(serviceScopeFactory, mapper, context => context.AccessLeases)
    { }

    /// <summary>
    /// The live-lease predicate as a shared, EF-translatable expression: no early end and the window open at
    /// <paramref name="now"/>. Every EF read for current authorization composes this; the stored procedures carry
    /// the same predicate and must not drift.
    /// </summary>
    private static System.Linq.Expressions.Expression<Func<EfModel, bool>> LiveAt(DateTime now)
        => l => l.Action == AccessLeaseAction.None && l.NotBefore <= now && l.NotAfter > now;

    public async Task<CoreEntity?> GetByAccessRequestIdAsync(Guid accessRequestId)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);

        // A request produces at most one lease ([IX_AccessLease_AccessRequestId] is unique); ordering by
        // CreationDate DESC + first is belt and braces, mirroring the stored procedure's TOP 1.
        var lease = await dbContext.AccessLeases
            .Where(l => l.AccessRequestId == accessRequestId)
            .OrderByDescending(l => l.CreationDate)
            .AsNoTracking()
            .FirstOrDefaultAsync();
        return Mapper.Map<CoreEntity>(lease);
    }

    public async Task<CoreEntity?> GetActiveByRequesterIdCipherIdAsync(Guid requesterId, Guid cipherId, DateTime now)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);
        var lease = await dbContext.AccessLeases
            .Where(l => l.RequesterId == requesterId && l.CipherId == cipherId)
            .Where(LiveAt(now))
            .OrderByDescending(l => l.NotAfter)
            .AsNoTracking()
            .FirstOrDefaultAsync();
        return Mapper.Map<CoreEntity>(lease);
    }

    public async Task<ICollection<CoreEntity>> GetManyActiveByRequesterIdAsync(Guid requesterId, DateTime now)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);
        var leases = await dbContext.AccessLeases
            .Where(l => l.RequesterId == requesterId)
            .Where(LiveAt(now))
            .OrderBy(l => l.NotAfter)
            .AsNoTracking()
            .ToListAsync();
        return Mapper.Map<List<CoreEntity>>(leases);
    }

    public async Task<CoreEntity?> GetActiveByCipherIdAsync(Guid cipherId, DateTime now)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);

        // Latest-ending, across all members, since the singleton guard blocks until the last in-window lease frees the
        // slot. Cipher-scoped, like that guard.
        var lease = await dbContext.AccessLeases
            .Where(l => l.CipherId == cipherId)
            .Where(LiveAt(now))
            .OrderByDescending(l => l.NotAfter)
            .AsNoTracking()
            .FirstOrDefaultAsync();
        return Mapper.Map<CoreEntity>(lease);
    }

    public async Task<ICollection<CoreEntity>> GetManyActiveByCollectionIdsAsync(IEnumerable<Guid> collectionIds, DateTime now)
    {
        var ids = collectionIds.ToList();
        if (ids.Count == 0)
        {
            return new List<CoreEntity>();
        }

        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);

        // Governance view: every currently-active lease on the supplied (caller-manageable) collections, across all
        // members -- not just the caller's own.
        var leases = await dbContext.AccessLeases
            .Where(l => ids.Contains(l.CollectionId))
            .Where(LiveAt(now))
            .OrderBy(l => l.NotAfter)
            .AsNoTracking()
            .ToListAsync();
        return Mapper.Map<List<CoreEntity>>(leases);
    }

    /// <remarks>
    /// Read Committed. The write takes the named lock PamAccess:{RequesterId}:{CipherId} first, as the stored procedure
    /// does with sp_getapplock. With <paramref name="enforceSingleActiveLease"/>, it then takes PamCipher:{CipherId}.
    /// Then it claims the request row, and each check runs as a separate statement. Only a deadlock victim runs again.
    /// The per-requester check always applies. The per-cipher check applies only with
    /// <paramref name="enforceSingleActiveLease"/>. See <see cref="MintFromApprovedRequestAsync"/>.
    /// </remarks>
    public Task<AccessLeaseMintOutcome> CreateFromApprovedRequestAsync(CoreEntity lease, DateTime now,
        bool enforceSingleActiveLease)
        => PamWriteRetry.RunAsync(() => MintFromApprovedRequestAsync(lease, now, enforceSingleActiveLease));

    private async Task<AccessLeaseMintOutcome> MintFromApprovedRequestAsync(CoreEntity lease, DateTime now,
        bool enforceSingleActiveLease)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);

        await using var transaction = await PamWriteTransaction.BeginAsync(dbContext);

        // The CipherId of a request does not change, so this read before the locks is correct. The procedure reads it
        // the same way, and puts the RequesterId of the caller in the lock name.
        var cipherId = await dbContext.AccessRequests
            .Where(r => r.Id == lease.AccessRequestId)
            .Select(r => (Guid?)r.CipherId)
            .FirstOrDefaultAsync();
        if (cipherId is null)
        {
            await transaction.RollbackAsync();
            return AccessLeaseMintOutcome.PreconditionFailed;
        }

        await transaction.LockAsync(PamLockKey.Access(lease.RequesterId, cipherId.Value));
        if (enforceSingleActiveLease)
        {
            await transaction.LockAsync(PamLockKey.Cipher(cipherId.Value));
        }

        try
        {
            // The claim of the request row makes a retraction and this activation wait for each other, as the
            // procedure's claim does. The claim finds the row by Id only. After a wait, a Postgres statement checks
            // its target row again, but not its subqueries. So the preconditions run in the next statement.
            await transaction.ClaimAsync(context => context.AccessRequests
                .Where(r => r.Id == lease.AccessRequestId)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.Action, r => r.Action)));

            // This read comes after the claim, so it sees the commit of a retraction or of another activation. It also
            // supplies the columns of the lease.
            var request = await dbContext.AccessRequests
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == lease.AccessRequestId
                    && r.RequesterId == lease.RequesterId
                    && r.Action == AccessRequestAction.Approved
                    // An extension applies in place at approval and never mints its own lease; it stays Approved with no produced lease.
                    && r.ExtensionOfLeaseId == null
                    && r.NotBefore <= now
                    && r.NotAfter > now
                    && !dbContext.AccessLeases.Any(l => l.AccessRequestId == r.Id));
            if (request is null)
            {
                await transaction.RollbackAsync();
                return AccessLeaseMintOutcome.PreconditionFailed;
            }

            // At most one live lease per requester and item, whatever the rule.
            var requesterHolds = await dbContext.AccessLeases
                .Where(l => l.RequesterId == request.RequesterId && l.CipherId == request.CipherId)
                .Where(LiveAt(now))
                .AnyAsync();
            if (requesterHolds)
            {
                await transaction.RollbackAsync();
                return AccessLeaseMintOutcome.RequesterActiveLeaseConflict;
            }

            if (enforceSingleActiveLease)
            {
                // Cipher comes from the request, not the caller's copy, to prevent a second concurrent lease.
                var conflict = await dbContext.AccessLeases
                    .Where(l => l.CipherId == request.CipherId)
                    .Where(LiveAt(now))
                    .AnyAsync();
                if (conflict)
                {
                    await transaction.RollbackAsync();
                    return AccessLeaseMintOutcome.SingleActiveLeaseConflict;
                }
            }

            var leaseEntity = Mapper.Map<EfModel>(lease);
            leaseEntity.OrganizationId = request.OrganizationId;
            leaseEntity.CollectionId = request.CollectionId;
            leaseEntity.CipherId = request.CipherId;
            leaseEntity.RequesterId = request.RequesterId;
            leaseEntity.Action = AccessLeaseAction.None;
            // Starts at this activation, never backdated to the request's window start (mirrors the procedure).
            // End stays the request's, so late activation shortens the lease.
            leaseEntity.NotBefore = now;
            leaseEntity.NotAfter = request.NotAfter;
            leaseEntity.RevokedDate = null;
            leaseEntity.RevokedBy = null;
            leaseEntity.CreationDate = now;

            await dbContext.AccessLeases.AddAsync(leaseEntity);
            await dbContext.SaveChangesAsync();
            await transaction.CommitAsync();

            return AccessLeaseMintOutcome.Minted;
        }
        catch (DbUpdateException e) when (IsDuplicateKeyException(e))
        {
            // The unique-index backstop ([IX_AccessLease_AccessRequestId]): a concurrent activation won the race
            // after our application-level precondition check passed. Same outcome as the guard catching it -- the
            // caller re-reads the winner. Anything else propagates: on a path that grants access to Vault Data, a
            // genuine persistence failure must not be reported as a benign outcome.
            await transaction.RollbackAsync();
            return AccessLeaseMintOutcome.PreconditionFailed;
        }
    }

    public async Task RevokeAsync(CoreEntity lease, AccessLeaseAction endAction, AccessDecision auditDecision, DateTime now)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);

        await using var transaction = await PamWriteTransaction.BeginAsync(dbContext);

        // The reason has no dedicated column, so it is preserved as a human AccessDecision (Deny) against the
        // lease's originating request, keeping the audit trail without a schema change. The request id is read from
        // the lease row rather than trusted from the caller's copy, matching the stored procedure's OUTPUT clause.
        var accessRequestId = await dbContext.AccessLeases
            .Where(l => l.Id == lease.Id)
            .Select(l => l.AccessRequestId)
            .FirstOrDefaultAsync();

        // The decision is recorded only when the transition actually happened, so a repeat or losing revoke never
        // appends a Deny verdict for a lease it did not end.
        var rowsAffected = await dbContext.AccessLeases
            .Where(l => l.Id == lease.Id && l.Action == AccessLeaseAction.None && l.NotAfter > now)
            .ExecuteUpdateAsync(s => s
                .SetProperty(l => l.Action, endAction)
                .SetProperty(l => l.RevokedDate, now)
                .SetProperty(l => l.RevokedBy, auditDecision.ApproverId));

        if (rowsAffected > 0)
        {
            var decisionEntity = Mapper.Map<EfDecision>(auditDecision);
            decisionEntity.AccessRequestId = accessRequestId;
            decisionEntity.DeciderKind = AccessDeciderKind.Human;
            decisionEntity.ConditionKind = null;
            decisionEntity.Verdict = AccessDecisionVerdict.Deny;
            decisionEntity.EvaluationContext = null;
            decisionEntity.CreationDate = now;

            await dbContext.AccessDecisions.AddAsync(decisionEntity);

            // The access-end trigger runs after commit; this row lets the rotation sweep retry it if it fails.
            var configId = await dbContext.PamRotationConfigs
                .Where(c => c.RotateOnAccessEnd && c.Enabled
                    && dbContext.AccessLeases.Any(l => l.Id == lease.Id && l.CipherId == c.CipherId))
                .Select(c => (Guid?)c.Id)
                .FirstOrDefaultAsync();
            if (configId is not null)
            {
                await dbContext.PamPendingAccessEnds.AddAsync(new EfPendingAccessEnd
                {
                    AccessLeaseId = lease.Id,
                    RotationConfigId = configId.Value,
                    CreationDate = now,
                });
            }

            await dbContext.SaveChangesAsync();
        }

        await transaction.CommitAsync();
    }

    public async Task<IReadOnlyList<PamExpiredLease>> ExpireDueAsync(DateTime now, DateTime since)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);

        // Expiry is derived, not stored; stamping SweptDate decides which run owns a lease.
        // The per-lease conditional update is the claim: a racing sweep that stamped it first leaves us zero rows.
        // The claim checks NotAfter again, as the procedure does. So a lease that an extension moved after this read
        // is not claimed, and the sweep takes it at its new end.
        var candidates = await dbContext.AccessLeases
            .Where(l => l.Action == AccessLeaseAction.None && l.SweptDate == null && l.NotAfter <= now &&
                l.NotAfter > since)
            .Select(l => new PamExpiredLease
            {
                Id = l.Id,
                OrganizationId = l.OrganizationId,
                CollectionId = l.CollectionId,
                CipherId = l.CipherId,
                RequesterId = l.RequesterId,
                NotBefore = l.NotBefore,
                NotAfter = l.NotAfter,
            })
            .ToListAsync();

        // The sweep uses one transaction, as the procedure does. If the sweep fails, it stamps no lease, and the next
        // sweep returns all of them. The claims go in Id order, so two sweeps do not deadlock.
        var swept = new List<PamExpiredLease>(candidates.Count);
        await using var transaction = await PamWriteTransaction.BeginAsync(dbContext);
        foreach (var candidate in candidates.OrderBy(c => c.Id))
        {
            var id = candidate.Id;
            var cipherId = candidate.CipherId;

            var claimed = await dbContext.AccessLeases
                .Where(l => l.Id == id && l.Action == AccessLeaseAction.None && l.SweptDate == null
                    && l.NotAfter <= now)
                .ExecuteUpdateAsync(s => s.SetProperty(l => l.SweptDate, now));
            if (claimed == 1)
            {
                // The caller runs the access-end trigger after this commits; this row lets the rotation sweep retry it
                // if it fails.
                var configId = await dbContext.PamRotationConfigs
                    .Where(c => c.CipherId == cipherId && c.RotateOnAccessEnd && c.Enabled)
                    .Select(c => (Guid?)c.Id)
                    .FirstOrDefaultAsync();
                if (configId is not null)
                {
                    await dbContext.PamPendingAccessEnds.AddAsync(new EfPendingAccessEnd
                    {
                        AccessLeaseId = id,
                        RotationConfigId = configId.Value,
                        CreationDate = now,
                    });
                    await dbContext.SaveChangesAsync();
                }

                swept.Add(candidate);
            }
        }

        await transaction.CommitAsync();
        return swept;
    }

    /// <summary>
    /// True when the write failed because a duplicate key was inserted -- here, the unique
    /// [IX_AccessLease_AccessRequestId] backstop tripping because a concurrent activation minted this request's
    /// lease first. Deliberately narrow so that any other write failure propagates rather than being reported as a
    /// benign mint outcome. Mirrors the Dapper counterpart's <c>SqlException.Number is 2601 or 2627</c>.
    /// </summary>
    /// <remarks>
    /// Distinct from <c>EntityFrameworkCache.IsDuplicateKeyException</c>, which only recognises primary-key
    /// violations: the backstop here is a unique <em>index</em>, which reports different codes on SQL Server
    /// (2601 rather than 2627) and SQLite (2067 rather than 1555).
    /// </remarks>
    private static bool IsDuplicateKeyException(DbUpdateException e) => e.InnerException switch
    {
        MySqlConnector.MySqlException my => my.ErrorCode == MySqlConnector.MySqlErrorCode.DuplicateKeyEntry,
        Microsoft.Data.SqlClient.SqlException ms => ms.Errors
            .Cast<Microsoft.Data.SqlClient.SqlError>()
            .Any(error => error.Number is 2601 or 2627),
        Npgsql.PostgresException pg => pg.SqlState == "23505",
        Microsoft.Data.Sqlite.SqliteException lite => lite.SqliteErrorCode == 19
            && lite.SqliteExtendedErrorCode is 1555 or 2067,
        _ => false,
    };
}
