using Bit.Core.SecretsManager.Entities;

namespace Bit.Core.SecretsManager.Commands.TrustPolicies.Interfaces;

public interface ICreateServiceAccountTrustPolicyCommand
{
    /// <summary>
    /// Compiles the template input into conditions and stores a new trust policy. The organization and
    /// service account ids are taken from <paramref name="serviceAccount"/>.
    /// </summary>
    Task<ServiceAccountTrustPolicy> CreateAsync(ServiceAccount serviceAccount, string name, string issuerUrl,
        string template, string? @namespace, string? serviceAccountName);
}
