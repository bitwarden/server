using AutoMapper;
using Bit.Infrastructure.EntityFramework.Repositories;
using Bit.Pam.Entities;
using Bit.Pam.Enums;
using Bit.Pam.Models;
using Bit.Pam.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using CoreEntity = Bit.Pam.Entities.AccessRequest;
using EfDecision = Bit.Infrastructure.EntityFramework.Pam.Models.AccessDecision;
using EfLease = Bit.Infrastructure.EntityFramework.Pam.Models.AccessLease;
using EfModel = Bit.Infrastructure.EntityFramework.Pam.Models.AccessRequest;

#nullable enable

namespace Bit.Infrastructure.EntityFramework.Pam.Repositories;

public class AccessRequestRepository : Repository<CoreEntity, EfModel, Guid>, IAccessRequestRepository
{
    public AccessRequestRepository(IServiceScopeFactory serviceScopeFactory, IMapper mapper)
        : base(serviceScopeFactory, mapper, context => context.AccessRequests)
    { }

    /// <remarks>
    /// Read Committed. The write takes the named lock PamAccess:{RequesterId}:{CipherId} first, as the stored procedure
    /// does with sp_getapplock. Then each check runs as a separate statement and sees the commit of the last holder.
    /// Only a deadlock victim runs again.
    /// </remarks>
    public Task<AccessRequestCreateOutcome> CreateIfNoOpenAsync(CoreEntity request, DateTime now)
        => PamWriteRetry.RunAsync(async () =>
        {
            using var scope = ServiceScopeFactory.CreateScope();
            var dbContext = GetDatabaseContext(scope);

            await using var transaction = await PamWriteTransaction.BeginAsync(dbContext);
            await transaction.LockAsync(PamLockKey.Access(request.RequesterId, request.CipherId));

            var conflict = await FindSubmitConflictAsync(dbContext, request.RequesterId, request.CipherId, now);
            if (conflict is not null)
            {
                await transaction.RollbackAsync();
                return conflict.Value;
            }

            var requestEntity = Mapper.Map<EfModel>(request);
            requestEntity.ExtensionOfLeaseId = null;
            requestEntity.Action = AccessRequestAction.None;
            requestEntity.ActionDate = null;
            await dbContext.AccessRequests.AddAsync(requestEntity);
            await dbContext.SaveChangesAsync();
            await transaction.CommitAsync();

            return AccessRequestCreateOutcome.Created;
        });

    /// <summary>
    /// Mirrors the submit checks: a live lease, then a pending request, then an approved one that has not been activated.
    /// Null when the submit may proceed.
    /// </summary>
    private static async Task<AccessRequestCreateOutcome?> FindSubmitConflictAsync(
        DatabaseContext dbContext, Guid requesterId, Guid cipherId, DateTime now)
    {
        if (await dbContext.AccessLeases.AnyAsync(l => l.RequesterId == requesterId && l.CipherId == cipherId
            && l.Action == AccessLeaseAction.None && l.NotBefore <= now && l.NotAfter > now))
        {
            return AccessRequestCreateOutcome.ActiveLeaseExists;
        }

        if (await dbContext.AccessRequests.AnyAsync(r => r.RequesterId == requesterId && r.CipherId == cipherId
            && r.NotAfter > now && r.Action == AccessRequestAction.None))
        {
            return AccessRequestCreateOutcome.PendingRequestExists;
        }

        if (await dbContext.AccessRequests.AnyAsync(r => r.RequesterId == requesterId && r.CipherId == cipherId
            && r.NotAfter > now && r.Action == AccessRequestAction.Approved
            && r.ExtensionOfLeaseId == null
            && !dbContext.AccessLeases.Any(l => l.AccessRequestId == r.Id)))
        {
            return AccessRequestCreateOutcome.ApprovedRequestExists;
        }

        return null;
    }

    /// <remarks>
    /// Read Committed. The write takes the named lock PamAccess:{RequesterId}:{CipherId} first, as the stored procedure
    /// does with sp_getapplock. Then each check runs as a separate statement and sees the commit of the last holder.
    /// Only a deadlock victim runs again.
    /// </remarks>
    public Task<AccessRequestCreateOutcome> CreateAutoApprovedAsync(CoreEntity request, AccessDecision decision)
        => PamWriteRetry.RunAsync(() => CreateAutoApprovedCoreAsync(request, decision));

    private async Task<AccessRequestCreateOutcome> CreateAutoApprovedCoreAsync(CoreEntity request, AccessDecision decision)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);

        await using var transaction = await PamWriteTransaction.BeginAsync(dbContext);
        await transaction.LockAsync(PamLockKey.Access(request.RequesterId, request.CipherId));

        // CreationDate is the submit time.
        var conflict = await FindSubmitConflictAsync(dbContext, request.RequesterId, request.CipherId, request.CreationDate);
        if (conflict is not null)
        {
            await transaction.RollbackAsync();
            return conflict.Value;
        }

        // ExtensionOfLeaseId stays null; an original request's lease points back via AccessLease.AccessRequestId.
        var requestEntity = Mapper.Map<EfModel>(request);
        requestEntity.ExtensionOfLeaseId = null;
        requestEntity.Action = AccessRequestAction.Approved;
        requestEntity.ActionDate = request.CreationDate;

        var decisionEntity = Mapper.Map<EfDecision>(decision);
        decisionEntity.AccessRequestId = request.Id;
        decisionEntity.DeciderKind = AccessDeciderKind.Automatic;
        decisionEntity.ApproverId = null;
        decisionEntity.Verdict = AccessDecisionVerdict.Approve;
        decisionEntity.Comment = null;
        decisionEntity.EvaluationContext = null;
        decisionEntity.CreationDate = request.CreationDate;

        await dbContext.AccessRequests.AddAsync(requestEntity);
        await dbContext.AccessDecisions.AddAsync(decisionEntity);
        await dbContext.SaveChangesAsync();

        await transaction.CommitAsync();

        return AccessRequestCreateOutcome.Created;
    }

    public async Task<CoreEntity?> GetActivePendingByRequesterIdCipherIdAsync(Guid requesterId, Guid cipherId, DateTime now)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);

        // A lapsed open request is derived Expired, so it does not block a fresh submission.
        var request = await dbContext.AccessRequests
            .Where(r => r.RequesterId == requesterId
                && r.CipherId == cipherId
                && r.Action == AccessRequestAction.None
                && r.NotAfter > now)
            .OrderByDescending(r => r.CreationDate)
            .AsNoTracking()
            .FirstOrDefaultAsync();
        return Mapper.Map<CoreEntity>(request);
    }

    public async Task<CoreEntity?> GetActiveApprovedByRequesterIdCipherIdAsync(Guid requesterId, Guid cipherId, DateTime now)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);

        // Includes future windows for the client to show. Excludes extensions, which never produce a lease of their
        // own.
        var request = await dbContext.AccessRequests
            .Where(r => r.RequesterId == requesterId
                && r.CipherId == cipherId
                && r.Action == AccessRequestAction.Approved
                && r.NotAfter > now
                && r.ExtensionOfLeaseId == null
                && !dbContext.AccessLeases.Any(l => l.AccessRequestId == r.Id))
            .OrderByDescending(r => r.CreationDate)
            .AsNoTracking()
            .FirstOrDefaultAsync();
        return Mapper.Map<CoreEntity>(request);
    }

    public async Task<AccessRequestDetails?> GetDetailsByIdAsync(Guid id, DateTime now)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);

        var request = await dbContext.AccessRequests
            .Where(r => r.Id == id)
            .AsNoTracking()
            .FirstOrDefaultAsync();
        if (request is null)
        {
            return null;
        }

        var usersById = await GetUsersByIdAsync(dbContext, new[] { request.RequesterId });
        var producedLeases = await GetLatestLeaseByRequestIdsAsync(dbContext, new[] { id });
        var decisionsByRequest = await GetDecisionsByRequestIdsAsync(dbContext, new[] { id });

        return ProjectDetails(request, producedLeases.GetValueOrDefault(id), now, usersById, decisionsByRequest);
    }

    public async Task<ICollection<AccessRequestDetails>> GetManyByRequesterIdAsync(Guid requesterId, DateTime? since,
        DateTime now)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);

        // The caller is the requester, so no requester identity is loaded.
        var requests = await dbContext.AccessRequests
            .Where(r => r.RequesterId == requesterId
                && (since == null
                    || r.CreationDate >= since
                    || ((r.Action == AccessRequestAction.None || r.Action == AccessRequestAction.Approved)
                        && r.NotAfter > now)))
            .OrderByDescending(r => r.CreationDate)
            .Take(250)
            .AsNoTracking()
            .ToListAsync();

        if (requests.Count == 0)
        {
            return new List<AccessRequestDetails>();
        }

        var requestIds = requests.Select(r => r.Id).ToList();
        var producedLeasesByRequest = await GetLatestLeaseByRequestIdsAsync(dbContext, requestIds);
        var decisionsByRequest = await GetDecisionsByRequestIdsAsync(dbContext, requestIds);

        return requests
            .Select(request => ProjectDetails(
                request, producedLeasesByRequest.GetValueOrDefault(request.Id), now,
                decisionsByRequest: decisionsByRequest))
            .ToList();
    }

    public async Task<ICollection<AccessRequestDetails>> GetManyInboxPendingByCollectionIdsAsync(IEnumerable<Guid> collectionIds, DateTime now)
    {
        var ids = collectionIds.ToList();
        if (ids.Count == 0)
        {
            return new List<AccessRequestDetails>();
        }

        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);

        var requests = await dbContext.AccessRequests
            .Where(r => ids.Contains(r.CollectionId)
                && r.Action == AccessRequestAction.None
                && r.NotAfter > now)
            .AsNoTracking()
            .ToListAsync();

        if (requests.Count == 0)
        {
            return new List<AccessRequestDetails>();
        }

        var usersById = await GetUsersByIdAsync(dbContext, requests.Select(r => r.RequesterId));

        // An open request has no lease or decisions yet.
        return requests
            .Select(request => ProjectDetails(request, lease: null, now, usersById))
            .ToList();
    }

    public async Task<AccessRequestHistoryPage> GetHistoryPageAsync(AccessRequestHistoryFilter filter)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);

        var manageable = filter.ManageableCollectionIds.ToList();
        var userId = filter.UserId;
        var since = filter.Since;
        var now = filter.Now;

        // Mirrors AccessRequest_ReadHistoryPage: how each request ended, from the request and its lease.
        var ended =
            from r in dbContext.AccessRequests
            where (manageable.Contains(r.CollectionId) || r.RequesterId == userId) && r.CreationDate >= since
            join l in dbContext.AccessLeases on r.Id equals l.AccessRequestId into leases
            from l in leases.DefaultIfEmpty()
            let status =
                r.ExtensionOfLeaseId != null && r.Action != AccessRequestAction.Denied
                    ? (AccessRequestHistoryStatus?)null
                : r.Action == AccessRequestAction.Denied ? AccessRequestHistoryStatus.Denied
                : r.Action == AccessRequestAction.Cancelled ? AccessRequestHistoryStatus.Canceled
                : r.Action == AccessRequestAction.None && r.NotAfter <= now ? AccessRequestHistoryStatus.Expired
                : r.Action != AccessRequestAction.Approved ? null
                : l == null && r.NotAfter <= now ? AccessRequestHistoryStatus.Expired
                : l == null ? null
                : l.Action == AccessLeaseAction.Revoked ? AccessRequestHistoryStatus.Revoked
                : l.Action == AccessLeaseAction.Cancelled || l.NotAfter <= now
                    ? AccessRequestHistoryStatus.SessionEnded
                : null
            where status != null
            select new
            {
                r.Id,
                r.CollectionId,
                r.RequesterId,
                r.CreationDate,
                Status = status!.Value,
            };

        // The filter options cover every ended row, so a filter never hides its own options.
        var requesterIds = await ended.Select(e => e.RequesterId).Distinct().ToListAsync();
        var usersById = await GetUsersByIdAsync(dbContext, requesterIds);
        var collectionIds = await ended.Select(e => e.CollectionId).Distinct().ToListAsync();

        var filtered = ended;
        if (filter.Statuses.Count > 0)
        {
            var statuses = filter.Statuses.ToList();
            filtered = filtered.Where(e => statuses.Contains(e.Status));
        }

        if (filter.CollectionIds.Count > 0)
        {
            var collections = filter.CollectionIds.ToList();
            filtered = filtered.Where(e => collections.Contains(e.CollectionId));
        }

        if (filter.RequesterIds.Count > 0)
        {
            var requesters = filter.RequesterIds.ToList();
            filtered = filtered.Where(e => requesters.Contains(e.RequesterId));
        }

        var total = await filtered.CountAsync();
        var pageIds = await filtered
            .OrderByDescending(e => e.CreationDate)
            .ThenByDescending(e => e.Id)
            .Skip(filter.Skip)
            .Take(filter.Take)
            .Select(e => e.Id)
            .ToListAsync();
        var requestsById = await dbContext.AccessRequests
            .Where(r => pageIds.Contains(r.Id))
            .AsNoTracking()
            .ToDictionaryAsync(r => r.Id);

        return new AccessRequestHistoryPage
        {
            Requests = (await ProjectInboxDetailsAsync(
                dbContext, pageIds.Select(id => requestsById[id]).ToList(), now)).ToList(),
            Total = total,
            Requesters = requesterIds
                .Select(id => new AccessRequestHistoryRequester
                {
                    Id = id,
                    Name = usersById.GetValueOrDefault(id).Name,
                    Email = usersById.GetValueOrDefault(id).Email,
                })
                .ToList(),
            CollectionIds = collectionIds,
        };
    }

    public async Task<ICollection<AccessRequestDetails>> GetManyInboxApprovedByCollectionIdsAsync(
        IEnumerable<Guid> collectionIds, DateTime now)
    {
        var ids = collectionIds.ToList();
        if (ids.Count == 0)
        {
            return new List<AccessRequestDetails>();
        }

        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);

        var requests = await dbContext.AccessRequests
            .Where(r => ids.Contains(r.CollectionId)
                && r.Action == AccessRequestAction.Approved
                && r.NotAfter > now)
            .AsNoTracking()
            .ToListAsync();

        // A lease ends at its request's NotAfter or, once extended, at its one extension's. So an extended lease that
        // outlived its request's window is reached through the extension read above.
        var extendedLeaseIds = requests
            .Where(r => r.ExtensionOfLeaseId != null)
            .Select(r => r.ExtensionOfLeaseId!.Value)
            .ToList();
        if (extendedLeaseIds.Count > 0)
        {
            var readIds = requests.Select(r => r.Id).ToHashSet();
            var parentIds = (await dbContext.AccessLeases
                    .Where(l => extendedLeaseIds.Contains(l.Id)
                        && l.Action == AccessLeaseAction.None
                        && l.NotAfter > now)
                    .Select(l => l.AccessRequestId)
                    .ToListAsync())
                .Where(parentId => !readIds.Contains(parentId))
                .Distinct()
                .ToList();
            if (parentIds.Count > 0)
            {
                requests.AddRange(await dbContext.AccessRequests
                    .Where(r => parentIds.Contains(r.Id))
                    .AsNoTracking()
                    .ToListAsync());
            }
        }

        return await ProjectInboxDetailsAsync(dbContext, requests, now);
    }

    /// <summary>Adds the requester, the produced lease and the decisions to inbox rows, keeping their order.</summary>
    private async Task<ICollection<AccessRequestDetails>> ProjectInboxDetailsAsync(
        DatabaseContext dbContext, List<EfModel> requests, DateTime now)
    {
        if (requests.Count == 0)
        {
            return new List<AccessRequestDetails>();
        }

        var requestIds = requests.Select(r => r.Id).ToList();
        var usersById = await GetUsersByIdAsync(dbContext, requests.Select(r => r.RequesterId));
        var producedLeasesByRequest = await GetLatestLeaseByRequestIdsAsync(dbContext, requestIds);
        var decisionsByRequest = await GetDecisionsByRequestIdsAsync(dbContext, requestIds);

        return requests
            .Select(request => ProjectDetails(
                request, producedLeasesByRequest.GetValueOrDefault(request.Id), now,
                usersById, decisionsByRequest))
            .ToList();
    }

    public async Task<bool> ResolveWithDecisionAsync(CoreEntity request, AccessDecision decision, AccessRequestAction action, DateTime now)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);

        await using var transaction = await PamWriteTransaction.BeginAsync(dbContext);

        var rowsAffected = await dbContext.AccessRequests
            .Where(r => r.Id == request.Id && r.Action == AccessRequestAction.None && r.NotAfter > now)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.Action, action)
                .SetProperty(r => r.ActionDate, now));

        if (rowsAffected > 0)
        {
            // The request id comes from the resolved request, not the caller's decision copy, as the procedure reuses
            // @AccessRequestId for both writes.
            var decisionEntity = Mapper.Map<EfDecision>(decision);
            decisionEntity.AccessRequestId = request.Id;
            decisionEntity.DeciderKind = AccessDeciderKind.Human;
            decisionEntity.ConditionKind = null;
            decisionEntity.EvaluationContext = null;
            decisionEntity.CreationDate = now;

            await dbContext.AccessDecisions.AddAsync(decisionEntity);
            await dbContext.SaveChangesAsync();
        }

        await transaction.CommitAsync();

        return rowsAffected > 0;
    }

    /// <remarks>
    /// Runs in a transaction so the claim's row lock holds across both statements.
    /// </remarks>
    public async Task<bool> CancelAsync(Guid id, DateTime now)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);

        await using var transaction = await PamWriteTransaction.BeginAsync(dbContext);

        await transaction.ClaimAsync(context => ClaimRequestRowAsync(context, id));

        // No decision is written, since a cancellation is not an approver verdict.
        var rowsAffected = await RetractableRequests(dbContext, id, now)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.Action, AccessRequestAction.Cancelled)
                .SetProperty(r => r.ActionDate, now));

        await transaction.CommitAsync();

        return rowsAffected > 0;
    }

    public async Task<bool> CancelWithDecisionAsync(CoreEntity request, AccessDecision decision, DateTime now)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);

        await using var transaction = await PamWriteTransaction.BeginAsync(dbContext);

        await transaction.ClaimAsync(context => ClaimRequestRowAsync(context, request.Id));

        // Inserted only alongside an actual transition, so a no-op never orphans a decision.
        var rowsAffected = await RetractableRequests(dbContext, request.Id, now)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.Action, AccessRequestAction.Denied)
                .SetProperty(r => r.ActionDate, now));

        if (rowsAffected > 0)
        {
            // Bound to the retracted request, not the caller's decision copy, as in ResolveWithDecisionAsync.
            var decisionEntity = Mapper.Map<EfDecision>(decision);
            decisionEntity.AccessRequestId = request.Id;
            decisionEntity.DeciderKind = AccessDeciderKind.Human;
            decisionEntity.ConditionKind = null;
            decisionEntity.EvaluationContext = null;
            decisionEntity.CreationDate = now;

            await dbContext.AccessDecisions.AddAsync(decisionEntity);
            await dbContext.SaveChangesAsync();
        }

        await transaction.CommitAsync();

        return rowsAffected > 0;
    }

    /// <summary>
    /// Locks the row with a no-op write (EF has no portable UPDLOCK), so a concurrent activation has either committed
    /// its lease or waits. Call it inside a transaction, or the lock ends with the statement. Keep it separate from
    /// the guard: a blocked PostgreSQL statement resumes with stale subqueries.
    /// </summary>
    private static Task ClaimRequestRowAsync(DatabaseContext dbContext, Guid id)
        => dbContext.AccessRequests
            .Where(r => r.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Action, r => r.Action));

    /// <summary>
    /// Locks the lease row with a no-op write, the EF stand-in for the extension procedure's UPDLOCK, HOLDLOCK. Same
    /// rules as <see cref="ClaimRequestRowAsync"/>: call it inside a transaction, and keep the guards in later
    /// statements so they see the committed state after any wait.
    /// </summary>
    private static Task ClaimLeaseRowAsync(DatabaseContext dbContext, Guid? leaseId)
        => dbContext.AccessLeases
            .Where(l => l.Id == leaseId)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.Action, l => l.Action));

    /// <summary>
    /// Shared by both cancel writes so their guard cannot drift. A request with a produced lease is revoked instead,
    /// a lapsed one is already derived Expired, and an applied extension is undone by revoking its parent lease.
    /// </summary>
    private static IQueryable<EfModel> RetractableRequests(DatabaseContext dbContext, Guid id, DateTime now)
        => dbContext.AccessRequests
            .Where(r => r.Id == id
                && (r.Action == AccessRequestAction.None || r.Action == AccessRequestAction.Approved)
                && r.NotAfter > now
                && !dbContext.AccessLeases.Any(l => l.AccessRequestId == id)
                && r.ExtensionOfLeaseId == null);

    public async Task<int> CountExtensionsByLeaseIdAsync(Guid leaseId)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);
        return await dbContext.AccessRequests.CountAsync(r => r.ExtensionOfLeaseId == leaseId);
    }

    /// <remarks>
    /// Read Committed. The write claims the lease row first, as the procedure does with UPDLOCK, HOLDLOCK. So an
    /// extension of another lease does not wait for it. Only a deadlock victim runs again.
    /// </remarks>
    public Task<AccessLeaseExtendOutcome> CreateApprovedExtensionAsync(CoreEntity request, AccessDecision decision, DateTime now, string? denialComment)
        => PamWriteRetry.RunAsync(() => CreateApprovedExtensionCoreAsync(request, decision, now, denialComment));

    private async Task<AccessLeaseExtendOutcome> CreateApprovedExtensionCoreAsync(CoreEntity request, AccessDecision decision, DateTime now, string? denialComment)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);

        // Read Committed plus the lease claim below: a concurrent extension, revoke, or expiry of this lease waits for
        // the commit, and each guard after the claim reads what it committed.
        await using var transaction = await PamWriteTransaction.BeginAsync(dbContext);

        var extensionOfLeaseId = request.ExtensionOfLeaseId;
        await transaction.ClaimAsync(context => ClaimLeaseRowAsync(context, extensionOfLeaseId));

        var lease = await dbContext.AccessLeases
            .Where(l => l.Id == extensionOfLeaseId
                && l.RequesterId == request.RequesterId
                && l.Action == AccessLeaseAction.None
                && l.NotAfter > now)
            .FirstOrDefaultAsync();

        if (lease is null)
        {
            // Still recorded, as a denied request that counts toward the extension cap; its window never applies.
            await WriteExtensionAsync(dbContext, request, decision, now,
                AccessRequestAction.Denied, AccessDecisionVerdict.Deny, denialComment);

            await dbContext.SaveChangesAsync();
            await transaction.CommitAsync();

            return AccessLeaseExtendOutcome.LeaseNotActive;
        }

        // A lease may be extended exactly once.
        var alreadyExtended = await dbContext.AccessRequests
            .AnyAsync(r => r.ExtensionOfLeaseId == extensionOfLeaseId);
        if (alreadyExtended)
        {
            await transaction.RollbackAsync();
            return AccessLeaseExtendOutcome.AlreadyExtended;
        }

        // No new lease is minted, which keeps the single-active-lease invariant; the lease's end moves to the
        // request's NotAfter.
        await WriteExtensionAsync(dbContext, request, decision, now,
            AccessRequestAction.Approved, AccessDecisionVerdict.Approve, comment: null);

        lease.NotAfter = request.NotAfter;

        await dbContext.SaveChangesAsync();
        await transaction.CommitAsync();

        return AccessLeaseExtendOutcome.Extended;
    }

    /// <summary>
    /// Stages the extension request and its automatic decision. The action and verdict are decided here, not taken
    /// from the caller's entities.
    /// </summary>
    private async Task WriteExtensionAsync(DatabaseContext dbContext, CoreEntity request, AccessDecision decision,
        DateTime now, AccessRequestAction action, AccessDecisionVerdict verdict, string? comment)
    {
        var requestEntity = Mapper.Map<EfModel>(request);
        requestEntity.Action = action;
        requestEntity.CreationDate = now;
        requestEntity.ActionDate = now;

        // The request id comes from the new request, not the caller's decision copy, as the procedure reuses
        // @AccessRequestId for both inserts.
        var decisionEntity = Mapper.Map<EfDecision>(decision);
        decisionEntity.AccessRequestId = requestEntity.Id;
        decisionEntity.DeciderKind = AccessDeciderKind.Automatic;
        decisionEntity.ApproverId = null;
        decisionEntity.ConditionKind = verdict == AccessDecisionVerdict.Approve ? decision.ConditionKind : null;
        decisionEntity.Verdict = verdict;
        decisionEntity.Comment = comment;
        decisionEntity.EvaluationContext = null;
        decisionEntity.CreationDate = now;

        await dbContext.AccessRequests.AddAsync(requestEntity);
        await dbContext.AccessDecisions.AddAsync(decisionEntity);
    }

    private static async Task<Dictionary<Guid, (string? Name, string? Email)>> GetUsersByIdAsync(
        DatabaseContext dbContext, IEnumerable<Guid> userIds)
    {
        var ids = userIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, (string? Name, string? Email)>();
        }

        return (await dbContext.Users
                .Where(u => ids.Contains(u.Id))
                .Select(u => new { u.Id, u.Name, u.Email })
                .AsNoTracking()
                .ToListAsync())
            .ToDictionary(u => u.Id, u => (u.Name, (string?)u.Email));
    }

    private static void ApplyRequesterIdentity(AccessRequestDetails details, EfModel request,
        Dictionary<Guid, (string? Name, string? Email)> usersById)
    {
        if (usersById.TryGetValue(request.RequesterId, out var identity))
        {
            details.RequesterName = identity.Name;
            details.RequesterEmail = identity.Email;
        }
    }

    /// <summary>Every read projects through here, so none can skip stamping the derived statuses.</summary>
    private AccessRequestDetails ProjectDetails(EfModel request, EfLease? lease, DateTime now,
        Dictionary<Guid, (string? Name, string? Email)>? usersById = null,
        Dictionary<Guid, List<AccessRequestDecision>>? decisionsByRequest = null)
    {
        var details = Mapper.Map<AccessRequestDetails>(request);
        if (usersById is not null)
        {
            ApplyRequesterIdentity(details, request, usersById);
        }
        ApplyDerivedStatuses(details, request, lease, now);
        if (decisionsByRequest is not null && decisionsByRequest.TryGetValue(request.Id, out var decisions))
        {
            details.Decisions = decisions;
        }
        return details;
    }

    private static void ApplyDerivedStatuses(AccessRequestDetails details, EfModel request, EfLease? lease, DateTime now)
        => details.StampDerivedStatuses(
            request.Action, lease is null ? null : (lease.Id, lease.Action, lease.NotAfter), now);

    /// <summary>
    /// Loads each request's produced lease. A request produces at most one, so taking the latest is only a fallback.
    /// </summary>
    private static async Task<Dictionary<Guid, EfLease>> GetLatestLeaseByRequestIdsAsync(
        DatabaseContext dbContext, IEnumerable<Guid> requestIds)
    {
        var ids = requestIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, EfLease>();
        }

        var leases = await dbContext.AccessLeases
            .Where(l => ids.Contains(l.AccessRequestId))
            .AsNoTracking()
            .ToListAsync();

        return leases
            .GroupBy(l => l.AccessRequestId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(l => l.CreationDate).First());
    }

    /// <summary>
    /// Loads each request's decisions oldest first, with a human approver's name and email, like the procedures'
    /// second result set.
    /// </summary>
    private static async Task<Dictionary<Guid, List<AccessRequestDecision>>> GetDecisionsByRequestIdsAsync(
        DatabaseContext dbContext, IEnumerable<Guid> requestIds)
    {
        var ids = requestIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, List<AccessRequestDecision>>();
        }

        var decisions = await dbContext.AccessDecisions
            .Where(d => ids.Contains(d.AccessRequestId))
            .OrderBy(d => d.AccessRequestId)
            .ThenBy(d => d.CreationDate)
            .AsNoTracking()
            .ToListAsync();

        var approverIds = decisions
            .Where(d => d.ApproverId.HasValue)
            .Select(d => d.ApproverId!.Value);
        var usersById = await GetUsersByIdAsync(dbContext, approverIds);

        return decisions
            .GroupBy(d => d.AccessRequestId)
            .ToDictionary(g => g.Key, g => g.Select(d =>
            {
                (string? Name, string? Email) identity = default;
                if (d.ApproverId.HasValue)
                {
                    usersById.TryGetValue(d.ApproverId.Value, out identity);
                }

                return new AccessRequestDecision
                {
                    DeciderKind = d.DeciderKind,
                    ApproverId = d.ApproverId,
                    Name = identity.Name,
                    Email = identity.Email,
                    Comment = d.Comment,
                    Verdict = d.Verdict,
                    DecidedAt = d.CreationDate,
                };
            }).ToList());
    }
}
