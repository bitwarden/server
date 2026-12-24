using AutoMapper;
using Bit.Infrastructure.EntityFramework.Repositories;
using Bit.Pam.Enums;
using Bit.Pam.Models;
using Bit.Pam.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using CoreEntity = Bit.Pam.Entities.PamRotationConfig;
using EfModel = Bit.Infrastructure.EntityFramework.Pam.Models.PamRotationConfig;

#nullable enable

namespace Bit.Infrastructure.EntityFramework.Pam.Repositories;

public class PamRotationConfigRepository : Repository<CoreEntity, EfModel, Guid>, IPamRotationConfigRepository
{
    public PamRotationConfigRepository(IServiceScopeFactory serviceScopeFactory, IMapper mapper)
        : base(serviceScopeFactory, mapper, context => context.PamRotationConfigs)
    { }

    public async Task<CoreEntity?> GetByCipherIdAsync(Guid cipherId)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);
        var config = await dbContext.PamRotationConfigs
            .Where(c => c.CipherId == cipherId)
            .AsNoTracking()
            .FirstOrDefaultAsync();
        return Mapper.Map<CoreEntity>(config);
    }

    public async Task<PamRotationConfigDetails?> GetDetailsByIdAsync(Guid id)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);
        return await DetailsQuery(dbContext).Where(c => c.Id == id).FirstOrDefaultAsync();
    }

    public async Task<ICollection<PamRotationConfigDetails>> GetManyDetailsByOrganizationIdAsync(Guid organizationId)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);
        return await DetailsQuery(dbContext).Where(c => c.OrganizationId == organizationId).ToListAsync();
    }

    public async Task<ICollection<CoreEntity>> GetManyDueAsync(DateTime now)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);

        var configs = await dbContext.PamRotationConfigs
            .Join(dbContext.PamTargetSystems, c => c.TargetSystemId, t => t.Id, (c, t) => new { Config = c, Target = t })
            .Where(x => x.Config.Enabled
                && x.Config.NextRotationDate != null
                && x.Config.NextRotationDate <= now
                && x.Target.Method == PamTargetSystemMethod.Automatic
                && x.Target.Status == PamTargetSystemStatus.Active
                // OfferRotation is the single creation point; a config already carrying work is not offered again.
                // Until the timeout sweep records a timed-out job it still blocks, so its reschedule is never raced.
                && !dbContext.PamRotationJobs.Any(j => j.RotationConfigId == x.Config.Id
                    && (j.Action == PamRotationJobAction.None || j.Action == PamRotationJobAction.Claimed)
                    && !dbContext.PamRotationJobTimeoutSweeps.Any(s => s.RotationJobId == j.Id)))
            .Select(x => x.Config)
            .AsNoTracking()
            .ToListAsync();

        return Mapper.Map<List<CoreEntity>>(configs);
    }

    public async Task<ICollection<CoreEntity>> GetManyPendingAccessEndAsync(DateTime createdBefore)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);

        var configs = await dbContext.PamRotationConfigs
            .Where(c => dbContext.PamPendingAccessEnds.Any(p => p.RotationConfigId == c.Id
                && p.CreationDate <= createdBefore))
            .AsNoTracking()
            .ToListAsync();

        return Mapper.Map<List<CoreEntity>>(configs);
    }

    public async Task DeletePendingAccessEndAsync(Guid configId, DateTime? createdOnOrBefore = null)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);
        await dbContext.PamPendingAccessEnds
            .Where(p => p.RotationConfigId == configId
                && (createdOnOrBefore == null || p.CreationDate <= createdOnOrBefore))
            .ExecuteDeleteAsync();
    }

    public async Task<bool> RaiseManualObligationOnAccessEndAsync(Guid configId, DateTime now)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);

        // Clearing the pending access end in the same transaction means a sweep retry racing the inline trigger
        // raises the obligation once.
        await using var transaction = await PamWriteTransaction.BeginAsync(dbContext);

        // The claim of the config row comes before the pending rows, as in a config delete, so the two writes do not
        // deadlock.
        await transaction.ClaimAsync(context => context.PamRotationConfigs
            .Where(c => c.Id == configId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.RevisionDate, c => c.RevisionDate)));

        var cleared = await dbContext.PamPendingAccessEnds
            .Where(p => p.RotationConfigId == configId)
            .ExecuteDeleteAsync();
        if (cleared == 0)
        {
            await transaction.RollbackAsync();
            return false;
        }

        await dbContext.PamRotationConfigs
            .Where(c => c.Id == configId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.NextRotationDate, now)
                .SetProperty(c => c.RevisionDate, now));

        await transaction.CommitAsync();
        return true;
    }

    public async Task<bool> AnyByTargetSystemAsync(Guid targetSystemId)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);
        return await dbContext.PamRotationConfigs.AnyAsync(c => c.TargetSystemId == targetSystemId);
    }

    public async Task<bool> DeleteWithJobsAsync(Guid configId)
        => await PamWriteRetry.RunAsync(() => DeleteGuardedAsync(configId));

    /// <summary>The FK cascade would take an active job with the config, so only DeleteWithJobsAsync deletes.</summary>
    public override Task DeleteAsync(CoreEntity obj)
        => throw new NotSupportedException($"Use {nameof(DeleteWithJobsAsync)}, which refuses while a job is active.");

    private async Task<bool> DeleteGuardedAsync(Guid configId)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);

        await using var transaction = await PamWriteTransaction.BeginAsync(dbContext);

        // A job create also claims the config row first. So a job create and this delete wait for each other, and the
        // active-job check sees each committed job. No job offered in between can be torn out from under its access
        // connector. A config that does not exist has no job, so the result is true, as in the procedure.
        await transaction.ClaimAsync(context => context.PamRotationConfigs
            .Where(c => c.Id == configId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.RevisionDate, c => c.RevisionDate)));

        var hasActiveJob = await dbContext.PamRotationJobs
            .AnyAsync(j => j.RotationConfigId == configId
                && (j.Action == PamRotationJobAction.None || j.Action == PamRotationJobAction.Claimed)
                && !dbContext.PamRotationJobTimeoutSweeps.Any(s => s.RotationJobId == j.Id));
        if (hasActiveJob)
        {
            await transaction.RollbackAsync();
            return false;
        }

        // The config's jobs, their attempts and the timeout journal go with it through the FK cascade.
        await dbContext.PamRotationConfigs.Where(c => c.Id == configId).ExecuteDeleteAsync();

        await transaction.CommitAsync();
        return true;
    }

    private static IQueryable<PamRotationConfigDetails> DetailsQuery(DatabaseContext dbContext) =>
        dbContext.PamRotationConfigs
            .Join(dbContext.PamTargetSystems, c => c.TargetSystemId, t => t.Id, (c, t) => new PamRotationConfigDetails
            {
                Id = c.Id,
                OrganizationId = c.OrganizationId,
                CipherId = c.CipherId,
                TargetSystemId = c.TargetSystemId,
                SealedData = c.SealedData,
                WrappedKey = c.WrappedKey,
                ScheduleCron = c.ScheduleCron,
                RotateOnAccessEnd = c.RotateOnAccessEnd,
                NextRotationDate = c.NextRotationDate,
                Enabled = c.Enabled,
                LastRotationDate = c.LastRotationDate,
                CreationDate = c.CreationDate,
                RevisionDate = c.RevisionDate,
                TargetSystemName = t.Name,
                TargetSystemMethod = t.Method,
                // A timed-out job stays active until the timeout sweep records it.
                HasActiveJob = dbContext.PamRotationJobs.Any(j => j.RotationConfigId == c.Id
                    && (j.Action == PamRotationJobAction.None || j.Action == PamRotationJobAction.Claimed)
                    && !dbContext.PamRotationJobTimeoutSweeps.Any(s => s.RotationJobId == j.Id)),
                // Mirrors PamRotationConfigDetailsView: the newest job counts as failed when it reported Failed, or
                // when it is unresolved and the sweep already recorded its timeout. No jobs yields false.
                LastJobFailed = dbContext.PamRotationJobs
                    .Where(j => j.RotationConfigId == c.Id)
                    .OrderByDescending(j => j.CreationDate)
                    .ThenByDescending(j => j.Id)
                    .Select(j => j.Action == PamRotationJobAction.Failed
                        || ((j.Action == PamRotationJobAction.None || j.Action == PamRotationJobAction.Claimed)
                            && dbContext.PamRotationJobTimeoutSweeps.Any(s => s.RotationJobId == j.Id)))
                    .FirstOrDefault(),
            })
            .AsNoTracking();
}
