#nullable enable
using Bit.Core.SecretsManager.Models.Data;
using Bit.Core.SecretsManager.Models.Data.AccessPolicyUpdates;

namespace Bit.Core.SecretsManager.Commands.AccessPolicies.Interfaces;

public interface IUpdateSecretAccessPoliciesCommand
{
    /// <summary>
    /// Applies access policy changes to a secret without modifying the secret itself.
    /// </summary>
    /// <param name="authorizedUpdates">The authorized diff, computed before the secret is locked.</param>
    /// <param name="requestedPolicies">The desired policies, re-diffed against committed state under the lock.</param>
    /// <returns>The changes that were applied. Empty if there was nothing to change.</returns>
    Task<SecretAccessPoliciesUpdates> UpdateAsync(SecretAccessPoliciesUpdates authorizedUpdates,
        SecretAccessPolicies requestedPolicies);
}
