using Bit.Core.Exceptions;
using Bit.Core.SecretsManager.Commands.TrustPolicies.Interfaces;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.Repositories;
using Bit.Core.SecretsManager.TrustPolicies;

namespace Bit.Commercial.Core.SecretsManager.Commands.TrustPolicies;

public class CreateServiceAccountTrustPolicyCommand : ICreateServiceAccountTrustPolicyCommand
{
    public const int MaxPoliciesPerServiceAccount = 20;

    private readonly IServiceAccountTrustPolicyRepository _trustPolicyRepository;

    public CreateServiceAccountTrustPolicyCommand(IServiceAccountTrustPolicyRepository trustPolicyRepository)
    {
        _trustPolicyRepository = trustPolicyRepository;
    }

    /// <inheritdoc />
    public async Task<ServiceAccountTrustPolicy> CreateAsync(ServiceAccount serviceAccount, string name,
        string issuerUrl, string template, string? @namespace, string? serviceAccountName)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new BadRequestException("Name is required.");
        }

        if (!TrustPolicyIssuerValidator.IsValid(issuerUrl))
        {
            throw new BadRequestException(
                "Issuer URL must be an https URL with a DNS host name, port 443, and no user info, query or fragment.");
        }

        // Only the kubernetes template exists; raw conditions are never accepted from the client.
        if (template != TrustPolicyConstants.TemplateKubernetes)
        {
            throw new BadRequestException("Unsupported trust policy template.");
        }

        if (!KubernetesTrustPolicyTemplate.TryCompile(@namespace, serviceAccountName, out var document)
            || document is null)
        {
            throw new BadRequestException("Namespace or service account name is not a valid Kubernetes name.");
        }

        // The count and insert are not atomic; a concurrent burst can exceed the limit by a small amount.
        var existing = await _trustPolicyRepository.CountByServiceAccountIdAsync(serviceAccount.Id);
        if (existing >= MaxPoliciesPerServiceAccount)
        {
            throw new BadRequestException(
                $"A service account can have at most {MaxPoliciesPerServiceAccount} trust policies.");
        }

        var policy = new ServiceAccountTrustPolicy
        {
            ServiceAccountId = serviceAccount.Id,
            OrganizationId = serviceAccount.OrganizationId,
            Name = name,
            IssuerUrl = issuerUrl,
            Template = template,
            ConditionsJson = TrustPolicyDocumentSerializer.Serialize(document),
        };
        return await _trustPolicyRepository.CreateAsync(policy);
    }
}
