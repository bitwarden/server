using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.Queries.TrustPolicies.Interfaces;
using Bit.Core.SecretsManager.Repositories;

namespace Bit.Commercial.Core.SecretsManager.Queries.TrustPolicies;

public class GetServiceAccountTrustPoliciesQuery : IGetServiceAccountTrustPoliciesQuery
{
    private readonly IServiceAccountTrustPolicyRepository _trustPolicyRepository;

    public GetServiceAccountTrustPoliciesQuery(IServiceAccountTrustPolicyRepository trustPolicyRepository)
    {
        _trustPolicyRepository = trustPolicyRepository;
    }

    /// <inheritdoc />
    public async Task<ICollection<ServiceAccountTrustPolicy>> GetByServiceAccountAsync(ServiceAccount serviceAccount)
    {
        return await _trustPolicyRepository.GetManyByServiceAccountIdAsync(serviceAccount.Id);
    }
}
