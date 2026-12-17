using Bit.Core.Repositories;
using Bit.Core.SecretsManager.Entities;

namespace Bit.Core.SecretsManager.Repositories;

public interface IServiceAccountTrustPolicyRepository : IRepository<ServiceAccountTrustPolicy, Guid>
{
    Task<ICollection<ServiceAccountTrustPolicy>> GetManyByServiceAccountIdAsync(Guid serviceAccountId);
    Task<int> CountByServiceAccountIdAsync(Guid serviceAccountId);
}
