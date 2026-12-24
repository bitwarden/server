using AutoMapper;
using Bit.Infrastructure.EntityFramework.Repositories;
using Bit.Pam.Enums;
using Bit.Pam.Models;
using Bit.Pam.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using CoreAssignment = Bit.Pam.Entities.PamAccessConnectorTargetAssignment;
using CoreEntity = Bit.Pam.Entities.PamAccessConnector;
using EfAssignment = Bit.Infrastructure.EntityFramework.Pam.Models.PamAccessConnectorTargetAssignment;
using EfModel = Bit.Infrastructure.EntityFramework.Pam.Models.PamAccessConnector;

#nullable enable

namespace Bit.Infrastructure.EntityFramework.Pam.Repositories;

public class PamAccessConnectorRepository : Repository<CoreEntity, EfModel, Guid>, IPamAccessConnectorRepository
{
    public PamAccessConnectorRepository(IServiceScopeFactory serviceScopeFactory, IMapper mapper)
        : base(serviceScopeFactory, mapper, context => context.PamAccessConnectors)
    { }

    public async Task<ICollection<CoreEntity>> GetManyByOrganizationIdAsync(Guid organizationId)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);
        var accessConnectors = await dbContext.PamAccessConnectors
            .Where(d => d.OrganizationId == organizationId)
            .AsNoTracking()
            .ToListAsync();
        return Mapper.Map<List<CoreEntity>>(accessConnectors);
    }

    public async Task<PamAccessConnectorDetails?> GetDetailsByApiKeyIdAsync(Guid apiKeyId)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);

        return await dbContext.PamAccessConnectors
            .Where(d => d.ApiKeyId == apiKeyId)
            .Join(dbContext.Organizations, d => d.OrganizationId, o => o.Id, (d, o) => new PamAccessConnectorDetails
            {
                Id = d.Id,
                OrganizationId = d.OrganizationId,
                Name = d.Name,
                ApiKeyId = d.ApiKeyId,
                Status = d.Status,
                LastHeartbeatDate = d.LastHeartbeatDate,
                CreationDate = d.CreationDate,
                RevisionDate = d.RevisionDate,
                OrganizationEnabled = o.Enabled,
                OrganizationUsePam = o.UsePam,
            })
            .AsNoTracking()
            .FirstOrDefaultAsync();
    }

    /// <remarks>
    /// Writes only the columns PamAccessConnector_Update does: ApiKeyId and OrganizationId never move, and
    /// LastHeartbeatDate has its own conditional bump so an edit cannot race the poll.
    /// </remarks>
    public override async Task ReplaceAsync(CoreEntity obj)
    {
        ArgumentNullException.ThrowIfNull(obj);

        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);
        await dbContext.PamAccessConnectors
            .Where(d => d.Id == obj.Id)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(d => d.Name, obj.Name)
                .SetProperty(d => d.Status, obj.Status)
                .SetProperty(d => d.RevisionDate, obj.RevisionDate));
    }

    public async Task UpdateHeartbeatAsync(Guid accessConnectorId, DateTime now, TimeSpan minInterval)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);

        // Conditional in the predicate rather than read-then-write, so concurrent requests cannot each decide the
        // value is stale.
        var staleBefore = now - minInterval;
        await dbContext.PamAccessConnectors
            .Where(d => d.Id == accessConnectorId && (d.LastHeartbeatDate == null || d.LastHeartbeatDate < staleBefore))
            .ExecuteUpdateAsync(setters => setters.SetProperty(d => d.LastHeartbeatDate, now));
    }

    /// <remarks>
    /// Releases the claimed jobs first, as PamAccessConnector_DeleteById does, since the release sweep joins
    /// PamAccessConnector and would miss them once the row is gone.
    /// </remarks>
    public override async Task DeleteAsync(CoreEntity obj)
    {
        ArgumentNullException.ThrowIfNull(obj);

        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);
        await using var transaction = await PamWriteTransaction.BeginAsync(dbContext);

        var now = DateTime.UtcNow;
        // The stored row, not obj.ApiKeyId, decides which credential goes.
        var apiKeyId = await dbContext.PamAccessConnectors
            .Where(d => d.Id == obj.Id)
            .Select(d => d.ApiKeyId)
            .FirstOrDefaultAsync();

        // Releases the access connector's live claims; their attempts derive as Abandoned, so only the end is
        // recorded. A timed-out claim is left as it was. The jobs change first, in Id order, and then their attempts.
        // Each attempt writer locks the job of the attempt first, so this order cannot make a deadlock. Each job UPDATE
        // states the claim again, so a job that a report resolved after this read keeps its outcome.
        var claimedJobIds = await dbContext.PamRotationJobs
            .Where(j => j.ClaimedByAccessConnectorId == obj.Id
                && j.Action == PamRotationJobAction.Claimed
                && j.ExpirationDate > now)
            .Select(j => j.Id)
            .ToListAsync();

        if (claimedJobIds.Count > 0)
        {
            foreach (var jobId in claimedJobIds.Order())
            {
                await dbContext.PamRotationJobs
                    .Where(j => j.Id == jobId
                        && j.ClaimedByAccessConnectorId == obj.Id
                        && j.Action == PamRotationJobAction.Claimed
                        && j.ExpirationDate > now)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(j => j.Action, PamRotationJobAction.None)
                        .SetProperty(j => j.ClaimedByAccessConnectorId, (Guid?)null)
                        .SetProperty(j => j.ClaimedDate, (DateTime?)null)
                        .SetProperty(j => j.NextClaimableDate, now));
            }

            await dbContext.PamRotationAttempts
                .Where(a => claimedJobIds.Contains(a.JobId)
                    && a.Action == PamRotationAttemptAction.None
                    && a.ResolvedDate == null)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(a => a.ResolvedDate, now));
        }

        // The assignment -> access connector FK is NO ACTION, so assignments must go before the access connector row.
        await dbContext.PamAccessConnectorTargetAssignments
            .Where(a => a.AccessConnectorId == obj.Id)
            .ExecuteDeleteAsync();

        await dbContext.PamAccessConnectors.Where(d => d.Id == obj.Id).ExecuteDeleteAsync();

        // The access connector -> ApiKey FK is NO ACTION as well, so the credential goes last.
        if (apiKeyId != Guid.Empty)
        {
            await dbContext.ApiKeys.Where(k => k.Id == apiKeyId).ExecuteDeleteAsync();
        }

        await transaction.CommitAsync();
    }

    public async Task CreateAssignmentAsync(CoreAssignment assignment)
    {
        ArgumentNullException.ThrowIfNull(assignment);

        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);
        var entity = Mapper.Map<EfAssignment>(assignment);
        await dbContext.PamAccessConnectorTargetAssignments.AddAsync(entity);
        await dbContext.SaveChangesAsync();
    }

    public async Task DeleteAssignmentAsync(Guid accessConnectorId, Guid targetSystemId)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);
        await dbContext.PamAccessConnectorTargetAssignments
            .Where(a => a.AccessConnectorId == accessConnectorId && a.TargetSystemId == targetSystemId)
            .ExecuteDeleteAsync();
    }

    public async Task<ICollection<CoreAssignment>> GetAssignmentsByOrganizationIdAsync(Guid organizationId)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);
        var assignments = await dbContext.PamAccessConnectorTargetAssignments
            .Where(a => a.OrganizationId == organizationId)
            .AsNoTracking()
            .ToListAsync();
        return Mapper.Map<List<CoreAssignment>>(assignments);
    }

    public async Task<bool> AssignmentExistsAsync(Guid accessConnectorId, Guid targetSystemId)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);
        return await dbContext.PamAccessConnectorTargetAssignments
            .AnyAsync(a => a.AccessConnectorId == accessConnectorId && a.TargetSystemId == targetSystemId);
    }
}
