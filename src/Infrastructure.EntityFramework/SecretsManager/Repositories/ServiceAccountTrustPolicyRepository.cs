using AutoMapper;
using Bit.Core.SecretsManager.Repositories;
using Bit.Infrastructure.EntityFramework.Repositories;
using Bit.Infrastructure.EntityFramework.SecretsManager.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bit.Infrastructure.EntityFramework.SecretsManager.Repositories;

public class ServiceAccountTrustPolicyRepository
    : Repository<Core.SecretsManager.Entities.ServiceAccountTrustPolicy, ServiceAccountTrustPolicy, Guid>,
        IServiceAccountTrustPolicyRepository
{
    public ServiceAccountTrustPolicyRepository(IServiceScopeFactory serviceScopeFactory, IMapper mapper)
        : base(serviceScopeFactory, mapper, (DatabaseContext context) => context.ServiceAccountTrustPolicies)
    {
    }

    public async Task<ICollection<Core.SecretsManager.Entities.ServiceAccountTrustPolicy>> GetManyByServiceAccountIdAsync(Guid serviceAccountId)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);
        var policies = await GetDbSet(dbContext)
            .Where(p => p.ServiceAccountId == serviceAccountId)
            .ToListAsync();

        return Mapper.Map<List<Core.SecretsManager.Entities.ServiceAccountTrustPolicy>>(policies);
    }

    public async Task<int> CountByServiceAccountIdAsync(Guid serviceAccountId)
    {
        using var scope = ServiceScopeFactory.CreateScope();
        var dbContext = GetDatabaseContext(scope);
        return await GetDbSet(dbContext).CountAsync(p => p.ServiceAccountId == serviceAccountId);
    }
}
