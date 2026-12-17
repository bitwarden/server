using Bit.Core.SecretsManager.Entities;

namespace Bit.Core.SecretsManager.Commands.TrustPolicies.Interfaces;

public interface IDeleteServiceAccountTrustPolicyCommand
{
    /// <summary>
    /// Deletes the policy. Throws NotFoundException when it does not belong to <paramref name="serviceAccount"/>.
    /// </summary>
    Task DeleteAsync(ServiceAccount serviceAccount, Guid trustPolicyId);
}
