#nullable enable
using Bit.Core.SecretsManager.Commands.AccessPolicies.Interfaces;
using Bit.Core.SecretsManager.Models.Data;
using Bit.Core.SecretsManager.Models.Data.AccessPolicyUpdates;
using Bit.Core.SecretsManager.Repositories;

namespace Bit.Commercial.Core.SecretsManager.Commands.AccessPolicies;

public class UpdateSecretAccessPoliciesCommand : IUpdateSecretAccessPoliciesCommand
{
    private readonly ISecretRepository _secretRepository;

    public UpdateSecretAccessPoliciesCommand(ISecretRepository secretRepository)
    {
        _secretRepository = secretRepository;
    }

    /// <inheritdoc />
    public async Task<SecretAccessPoliciesUpdates> UpdateAsync(SecretAccessPoliciesUpdates authorizedUpdates,
        SecretAccessPolicies requestedPolicies)
    {
        if (!authorizedUpdates.HasUpdates())
        {
            return authorizedUpdates;
        }

        return await _secretRepository.UpdateAccessPoliciesAsync(authorizedUpdates, requestedPolicies);
    }
}
