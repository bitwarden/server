using Bit.Core.Exceptions;
using Bit.Core.SecretsManager.Commands.TrustPolicies.Interfaces;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.Repositories;

namespace Bit.Commercial.Core.SecretsManager.Commands.TrustPolicies;

public class DeleteServiceAccountTrustPolicyCommand : IDeleteServiceAccountTrustPolicyCommand
{
    private readonly IServiceAccountTrustPolicyRepository _trustPolicyRepository;

    public DeleteServiceAccountTrustPolicyCommand(IServiceAccountTrustPolicyRepository trustPolicyRepository)
    {
        _trustPolicyRepository = trustPolicyRepository;
    }

    /// <inheritdoc />
    public async Task DeleteAsync(ServiceAccount serviceAccount, Guid trustPolicyId)
    {
        var policy = await _trustPolicyRepository.GetByIdAsync(trustPolicyId);
        if (policy == null || policy.ServiceAccountId != serviceAccount.Id)
        {
            throw new NotFoundException();
        }

        await _trustPolicyRepository.DeleteAsync(policy);
    }
}
