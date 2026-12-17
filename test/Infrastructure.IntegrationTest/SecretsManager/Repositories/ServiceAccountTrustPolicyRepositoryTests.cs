using Bit.Core.Repositories;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.Repositories;
using Bit.Infrastructure.IntegrationTest.AdminConsole;
using Xunit;

namespace Bit.Infrastructure.IntegrationTest.SecretsManager.Repositories;

public class ServiceAccountTrustPolicyRepositoryTests
{
    [DatabaseTheory, DatabaseData]
    public async Task CreateAsync_ThenGetById_RoundTripsFields(
        IOrganizationRepository organizationRepository,
        IServiceAccountRepository serviceAccountRepository,
        IServiceAccountTrustPolicyRepository trustPolicyRepository)
    {
        var serviceAccount = await CreateServiceAccountAsync(organizationRepository, serviceAccountRepository);

        var created = await trustPolicyRepository.CreateAsync(BuildPolicy(serviceAccount, "policy-1"));

        var persisted = await trustPolicyRepository.GetByIdAsync(created.Id);
        Assert.NotNull(persisted);
        Assert.Equal(serviceAccount.Id, persisted.ServiceAccountId);
        Assert.Equal(serviceAccount.OrganizationId, persisted.OrganizationId);
        Assert.Equal("policy-1", persisted.Name);
        Assert.Equal("https://issuer.example.com", persisted.IssuerUrl);
        Assert.Equal("kubernetes", persisted.Template);
        Assert.Equal("""{"sub":"system:serviceaccount:ns:sa"}""", persisted.ConditionsJson);
    }

    [DatabaseTheory, DatabaseData]
    public async Task ReplaceAsync_UpdatesFields(
        IOrganizationRepository organizationRepository,
        IServiceAccountRepository serviceAccountRepository,
        IServiceAccountTrustPolicyRepository trustPolicyRepository)
    {
        var serviceAccount = await CreateServiceAccountAsync(organizationRepository, serviceAccountRepository);
        var created = await trustPolicyRepository.CreateAsync(BuildPolicy(serviceAccount, "before"));

        created.Name = "after";
        created.IssuerUrl = "https://other.example.com";
        created.ConditionsJson = """{"sub":"other"}""";
        await trustPolicyRepository.ReplaceAsync(created);

        var persisted = await trustPolicyRepository.GetByIdAsync(created.Id);
        Assert.NotNull(persisted);
        Assert.Equal("after", persisted.Name);
        Assert.Equal("https://other.example.com", persisted.IssuerUrl);
        Assert.Equal("""{"sub":"other"}""", persisted.ConditionsJson);
    }

    [DatabaseTheory, DatabaseData]
    public async Task DeleteAsync_RemovesPolicy(
        IOrganizationRepository organizationRepository,
        IServiceAccountRepository serviceAccountRepository,
        IServiceAccountTrustPolicyRepository trustPolicyRepository)
    {
        var serviceAccount = await CreateServiceAccountAsync(organizationRepository, serviceAccountRepository);
        var created = await trustPolicyRepository.CreateAsync(BuildPolicy(serviceAccount, "doomed"));

        await trustPolicyRepository.DeleteAsync(created);

        Assert.Null(await trustPolicyRepository.GetByIdAsync(created.Id));
    }

    [DatabaseTheory, DatabaseData]
    public async Task GetManyByServiceAccountIdAsync_ReturnsOnlyPoliciesOfThatServiceAccount(
        IOrganizationRepository organizationRepository,
        IServiceAccountRepository serviceAccountRepository,
        IServiceAccountTrustPolicyRepository trustPolicyRepository)
    {
        var serviceAccount = await CreateServiceAccountAsync(organizationRepository, serviceAccountRepository);
        var otherServiceAccount = await CreateServiceAccountAsync(organizationRepository, serviceAccountRepository);
        var first = await trustPolicyRepository.CreateAsync(BuildPolicy(serviceAccount, "first"));
        var second = await trustPolicyRepository.CreateAsync(BuildPolicy(serviceAccount, "second"));
        await trustPolicyRepository.CreateAsync(BuildPolicy(otherServiceAccount, "other"));

        var result = await trustPolicyRepository.GetManyByServiceAccountIdAsync(serviceAccount.Id);

        Assert.Equal(
            new[] { first.Id, second.Id }.OrderBy(i => i),
            result.Select(p => p.Id).OrderBy(i => i));
    }

    [DatabaseTheory, DatabaseData]
    public async Task CountByServiceAccountIdAsync_CountsOnlyPoliciesOfThatServiceAccount(
        IOrganizationRepository organizationRepository,
        IServiceAccountRepository serviceAccountRepository,
        IServiceAccountTrustPolicyRepository trustPolicyRepository)
    {
        var serviceAccount = await CreateServiceAccountAsync(organizationRepository, serviceAccountRepository);
        var otherServiceAccount = await CreateServiceAccountAsync(organizationRepository, serviceAccountRepository);
        await trustPolicyRepository.CreateAsync(BuildPolicy(serviceAccount, "first"));
        await trustPolicyRepository.CreateAsync(BuildPolicy(serviceAccount, "second"));
        await trustPolicyRepository.CreateAsync(BuildPolicy(otherServiceAccount, "other"));

        Assert.Equal(2, await trustPolicyRepository.CountByServiceAccountIdAsync(serviceAccount.Id));
        Assert.Equal(1, await trustPolicyRepository.CountByServiceAccountIdAsync(otherServiceAccount.Id));
        Assert.Equal(0, await trustPolicyRepository.CountByServiceAccountIdAsync(Guid.NewGuid()));
    }

    [DatabaseTheory, DatabaseData]
    public async Task DeleteManyByIdAsync_ServiceAccount_CascadesToTrustPolicies(
        IOrganizationRepository organizationRepository,
        IServiceAccountRepository serviceAccountRepository,
        IServiceAccountTrustPolicyRepository trustPolicyRepository)
    {
        var serviceAccount = await CreateServiceAccountAsync(organizationRepository, serviceAccountRepository);
        var survivor = await CreateServiceAccountAsync(organizationRepository, serviceAccountRepository);
        var doomed = await trustPolicyRepository.CreateAsync(BuildPolicy(serviceAccount, "doomed"));
        var kept = await trustPolicyRepository.CreateAsync(BuildPolicy(survivor, "kept"));

        await serviceAccountRepository.DeleteManyByIdAsync(new[] { serviceAccount.Id });

        Assert.Null(await trustPolicyRepository.GetByIdAsync(doomed.Id));
        Assert.Equal(0, await trustPolicyRepository.CountByServiceAccountIdAsync(serviceAccount.Id));
        Assert.NotNull(await trustPolicyRepository.GetByIdAsync(kept.Id));
    }

    private static async Task<ServiceAccount> CreateServiceAccountAsync(
        IOrganizationRepository organizationRepository,
        IServiceAccountRepository serviceAccountRepository)
    {
        var organization = await organizationRepository.CreateTestOrganizationAsync();
        return await serviceAccountRepository.CreateAsync(new ServiceAccount
        {
            OrganizationId = organization.Id,
            Name = $"sa-{Guid.NewGuid()}",
        });
    }

    private static ServiceAccountTrustPolicy BuildPolicy(ServiceAccount serviceAccount, string name) => new()
    {
        ServiceAccountId = serviceAccount.Id,
        OrganizationId = serviceAccount.OrganizationId,
        Name = name,
        IssuerUrl = "https://issuer.example.com",
        Template = "kubernetes",
        ConditionsJson = """{"sub":"system:serviceaccount:ns:sa"}""",
    };
}
