using System.Data;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.Repositories;
using Bit.Core.Settings;
using Bit.Infrastructure.Dapper.Repositories;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Bit.Infrastructure.Dapper.SecretsManager.Repositories;

public class ServiceAccountTrustPolicyRepository : Repository<ServiceAccountTrustPolicy, Guid>, IServiceAccountTrustPolicyRepository
{
    public ServiceAccountTrustPolicyRepository(GlobalSettings globalSettings)
        : this(globalSettings.SqlServer.ConnectionString, globalSettings.SqlServer.ReadOnlyConnectionString)
    { }

    public ServiceAccountTrustPolicyRepository(string connectionString, string readOnlyConnectionString)
        : base(connectionString, readOnlyConnectionString)
    { }

    public async Task<ICollection<ServiceAccountTrustPolicy>> GetManyByServiceAccountIdAsync(Guid serviceAccountId)
    {
        using var connection = new SqlConnection(ConnectionString);
        var results = await connection.QueryAsync<ServiceAccountTrustPolicy>(
            $"[{Schema}].[ServiceAccountTrustPolicy_ReadByServiceAccountId]",
            new { ServiceAccountId = serviceAccountId },
            commandType: CommandType.StoredProcedure);

        return results.ToList();
    }

    public async Task<int> CountByServiceAccountIdAsync(Guid serviceAccountId)
    {
        using var connection = new SqlConnection(ReadOnlyConnectionString);
        return await connection.ExecuteScalarAsync<int>(
            $"[{Schema}].[ServiceAccountTrustPolicy_CountByServiceAccountId]",
            new { ServiceAccountId = serviceAccountId },
            commandType: CommandType.StoredProcedure);
    }
}
