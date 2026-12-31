using System.Data.Common;
using AutoMapper;
using Bit.Infrastructure.EntityFramework.Repositories;
using Bit.Pam.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using CoreEntity = Bit.Pam.Entities.PamTargetSystem;
using EfModel = Bit.Infrastructure.EntityFramework.Pam.Models.PamTargetSystem;

#nullable enable

namespace Bit.Infrastructure.EntityFramework.Pam.Repositories;

public class PamTargetSystemRepository : Repository<CoreEntity, EfModel, Guid>, IPamTargetSystemRepository
{
    public PamTargetSystemRepository(IServiceScopeFactory serviceScopeFactory, IMapper mapper)
        : base(serviceScopeFactory, mapper, context => context.PamTargetSystems)
    { }

    public async Task<ICollection<CoreEntity>> GetManyByOrganizationIdAsync(Guid organizationId)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);
        // Unordered, as in PamTargetSystem_ReadByOrganizationId; callers sort for display.
        var targets = await dbContext.PamTargetSystems
            .Where(t => t.OrganizationId == organizationId)
            .AsNoTracking()
            .ToListAsync();
        return Mapper.Map<List<CoreEntity>>(targets);
    }

    /// <remarks>
    /// Mirrors PamTargetSystem_DeleteWithAssignments: assignments go first (NO ACTION FK), and a config naming the
    /// target refuses the delete, since it configures a credential rather than linking two rows.
    /// </remarks>
    public async Task<bool> DeleteWithAssignmentsAsync(Guid targetSystemId)
        => await PamWriteRetry.RunAsync(() => DeleteWithAssignmentsInternalAsync(targetSystemId));

    private async Task<bool> DeleteWithAssignmentsInternalAsync(Guid targetSystemId)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);

        // No lock. The FK from PamRotationConfig.TargetSystemId is NO ACTION, so the database refuses the target
        // delete while a config names the target. A config that commits after this check makes the target delete
        // fail with an FK error, and that error also gives false.
        await using var transaction = await PamWriteTransaction.BeginAsync(dbContext);

        var hasConfig = await dbContext.PamRotationConfigs.AnyAsync(c => c.TargetSystemId == targetSystemId);
        if (hasConfig)
        {
            await transaction.RollbackAsync();
            return false;
        }

        await dbContext.PamAccessConnectorTargetAssignments
            .Where(a => a.TargetSystemId == targetSystemId)
            .ExecuteDeleteAsync();

        try
        {
            await dbContext.PamTargetSystems.Where(t => t.Id == targetSystemId).ExecuteDeleteAsync();
        }
        catch (DbException e) when (e is Npgsql.PostgresException { SqlState: "23503" }
            or MySqlConnector.MySqlException { ErrorCode: MySqlConnector.MySqlErrorCode.RowIsReferenced2 }
            or Microsoft.Data.SqlClient.SqlException { Number: 547 }
            or Microsoft.Data.Sqlite.SqliteException { SqliteExtendedErrorCode: 787 })
        {
            await transaction.RollbackAsync();
            return false;
        }

        await transaction.CommitAsync();
        return true;
    }
}
