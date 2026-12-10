#nullable enable
using Bit.Core.SecretsManager.Models.Data.AccessPolicyUpdates;

namespace Bit.Core.SecretsManager.Commands.AccessPolicies.Interfaces;

public interface IUpdateSecretAccessPoliciesCommand
{
    /// <summary>
    /// Applies access policy changes to a secret without modifying the secret itself.
    /// </summary>
    Task UpdateAsync(SecretAccessPoliciesUpdates accessPoliciesUpdates);
}
