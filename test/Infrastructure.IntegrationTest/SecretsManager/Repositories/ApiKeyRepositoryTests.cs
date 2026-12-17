using Bit.Core.Repositories;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.Enums;
using Bit.Core.SecretsManager.Repositories;
using Bit.Infrastructure.IntegrationTest.AdminConsole;
using Xunit;

namespace Bit.Infrastructure.IntegrationTest.SecretsManager.Repositories;

public class ApiKeyRepositoryTests
{
    [DatabaseTheory, DatabaseData]
    public async Task CreateAsync_WithoutExplicitKind_DefaultsToAccessToken(
        IOrganizationRepository organizationRepository,
        IServiceAccountRepository serviceAccountRepository,
        IApiKeyRepository apiKeyRepository)
    {
        var serviceAccount = await CreateServiceAccountAsync(organizationRepository, serviceAccountRepository);

        var created = await apiKeyRepository.CreateAsync(BuildApiKey(serviceAccount.Id));

        var persisted = await apiKeyRepository.GetByIdAsync(created.Id);
        Assert.NotNull(persisted);
        Assert.Equal(ApiKeyKind.AccessToken, persisted.Kind);
    }

    [DatabaseTheory, DatabaseData]
    public async Task CreateAsync_DecryptOnlyKind_RoundTripsKind(
        IOrganizationRepository organizationRepository,
        IServiceAccountRepository serviceAccountRepository,
        IApiKeyRepository apiKeyRepository)
    {
        var serviceAccount = await CreateServiceAccountAsync(organizationRepository, serviceAccountRepository);
        var apiKey = BuildApiKey(serviceAccount.Id);
        apiKey.Kind = ApiKeyKind.DecryptOnly;

        var created = await apiKeyRepository.CreateAsync(apiKey);

        var persisted = await apiKeyRepository.GetByIdAsync(created.Id);
        Assert.NotNull(persisted);
        Assert.Equal(ApiKeyKind.DecryptOnly, persisted.Kind);
        Assert.Equal(serviceAccount.Id, persisted.ServiceAccountId);
        Assert.Equal(apiKey.ClientSecretHash, persisted.ClientSecretHash);
        Assert.Equal(apiKey.EncryptedPayload, persisted.EncryptedPayload);
    }

    [DatabaseTheory, DatabaseData]
    public async Task CreateAsync_DecryptOnlyKindWithoutServiceAccount_Throws(
        IApiKeyRepository apiKeyRepository)
    {
        var apiKey = BuildApiKey(null);
        apiKey.Kind = ApiKeyKind.DecryptOnly;

        await Assert.ThrowsAnyAsync<Exception>(() => apiKeyRepository.CreateAsync(apiKey));
    }

    [DatabaseTheory, DatabaseData]
    public async Task CreateAsync_DecryptOnlyKindWithoutClientSecretHash_Throws(
        IOrganizationRepository organizationRepository,
        IServiceAccountRepository serviceAccountRepository,
        IApiKeyRepository apiKeyRepository)
    {
        var serviceAccount = await CreateServiceAccountAsync(organizationRepository, serviceAccountRepository);
        var apiKey = BuildApiKey(serviceAccount.Id);
        apiKey.Kind = ApiKeyKind.DecryptOnly;
        apiKey.ClientSecretHash = null;

        await Assert.ThrowsAnyAsync<Exception>(() => apiKeyRepository.CreateAsync(apiKey));
    }

    [DatabaseTheory, DatabaseData]
    public async Task CreateAsync_DecryptOnlyKindWithoutEncryptedPayload_Throws(
        IOrganizationRepository organizationRepository,
        IServiceAccountRepository serviceAccountRepository,
        IApiKeyRepository apiKeyRepository)
    {
        var serviceAccount = await CreateServiceAccountAsync(organizationRepository, serviceAccountRepository);
        var apiKey = BuildApiKey(serviceAccount.Id);
        apiKey.Kind = ApiKeyKind.DecryptOnly;
        // The column is NOT NULL regardless of kind, so a null payload is rejected either way.
        apiKey.EncryptedPayload = null!;

        await Assert.ThrowsAnyAsync<Exception>(() => apiKeyRepository.CreateAsync(apiKey));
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

    private static ApiKey BuildApiKey(Guid? serviceAccountId) => new()
    {
        ServiceAccountId = serviceAccountId,
        Name = $"key-{Guid.NewGuid()}",
        ClientSecretHash = "client-secret-hash",
        Scope = """["api.secrets"]""",
        EncryptedPayload = "encrypted-payload",
        Key = "encrypted-key",
    };
}
