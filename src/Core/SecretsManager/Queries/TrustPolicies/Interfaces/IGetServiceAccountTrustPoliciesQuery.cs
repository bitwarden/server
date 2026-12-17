using Bit.Core.SecretsManager.Entities;

namespace Bit.Core.SecretsManager.Queries.TrustPolicies.Interfaces;

public interface IGetServiceAccountTrustPoliciesQuery
{
    Task<ICollection<ServiceAccountTrustPolicy>> GetByServiceAccountAsync(ServiceAccount serviceAccount);
}
