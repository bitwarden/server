using Bit.Api.IntegrationTest.Factories;
using Bit.Api.IntegrationTest.SecretsManager.Helpers;
using Bit.Core.Exceptions;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.Enums.AccessPolicies;
using Bit.Core.SecretsManager.Models.Data;
using Bit.Core.SecretsManager.Models.Data.AccessPolicyUpdates;
using Bit.Core.SecretsManager.Repositories;
using Xunit;

namespace Bit.Api.IntegrationTest.SecretsManager.Repositories;

public class SecretRepositoryAccessPoliciesTests : IClassFixture<ApiApplicationFactory>, IAsyncLifetime
{
    private const string MockEncryptedString =
        "2.3Uk+WNBIoU5xzmVFNcoWzz==|1MsPIYuRfdOHfu/0uY6H2Q==|/98sp4wb6pHP1VTZ9JcNCYgQjEUMFPlqJgCwRk1YXKg=";

    private readonly ApiApplicationFactory _factory;
    private readonly ISecretRepository _secretRepository;
    private readonly IServiceAccountRepository _serviceAccountRepository;
    private readonly IAccessPolicyRepository _accessPolicyRepository;

    private Guid _organizationId;

    public SecretRepositoryAccessPoliciesTests(ApiApplicationFactory factory)
    {
        _factory = factory;
        _secretRepository = factory.GetService<ISecretRepository>();
        _serviceAccountRepository = factory.GetService<IServiceAccountRepository>();
        _accessPolicyRepository = factory.GetService<IAccessPolicyRepository>();
    }

    public async Task InitializeAsync()
    {
        var email = $"integration-test{Guid.NewGuid()}@bitwarden.com";
        await _factory.LoginWithNewAccount(email);
        var organization = await new SecretsManagerOrganizationHelper(_factory, email).CreateSmOrganizationAsync();
        _organizationId = organization.Id;
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task UpdateAccessPoliciesAsync_CreateUpdateDelete_AppliesAllOperations()
    {
        var secret = await CreateSecretAsync();
        var kept = await CreateServiceAccountAsync();
        var removed = await CreateServiceAccountAsync();
        var added = await CreateServiceAccountAsync();
        await _accessPolicyRepository.CreateManyAsync([
            ServiceAccountPolicy(secret.Id, kept.Id, read: true, write: true),
            ServiceAccountPolicy(secret.Id, removed.Id, read: true, write: false)
        ]);

        await _secretRepository.UpdateAccessPoliciesAsync(new SecretAccessPoliciesUpdates
        {
            SecretId = secret.Id,
            OrganizationId = _organizationId,
            ServiceAccountAccessPolicyUpdates =
            [
                Update(AccessPolicyOperation.Update, ServiceAccountPolicy(secret.Id, kept.Id, read: true, write: false)),
                Update(AccessPolicyOperation.Delete, ServiceAccountPolicy(secret.Id, removed.Id, read: true, write: false)),
                Update(AccessPolicyOperation.Create, ServiceAccountPolicy(secret.Id, added.Id, read: true, write: true))
            ]
        }, Requested(secret.Id,
            ServiceAccountPolicy(secret.Id, kept.Id, read: true, write: false),
            ServiceAccountPolicy(secret.Id, added.Id, read: true, write: true)));

        var result = await _accessPolicyRepository.GetSecretAccessPoliciesAsync(secret.Id, Guid.NewGuid());
        Assert.NotNull(result);
        var policies = result.ServiceAccountAccessPolicies.ToList();
        Assert.Equal(2, policies.Count);
        var keptPolicy = Assert.Single(policies, p => p.ServiceAccountId == kept.Id);
        Assert.True(keptPolicy.Read);
        Assert.False(keptPolicy.Write);
        var addedPolicy = Assert.Single(policies, p => p.ServiceAccountId == added.Id);
        Assert.True(addedPolicy.Read);
        Assert.True(addedPolicy.Write);
        Assert.DoesNotContain(policies, p => p.ServiceAccountId == removed.Id);
    }

    [Fact]
    public async Task UpdateAccessPoliciesAsync_DeletingEveryPolicy_LeavesSecretWithoutPolicies()
    {
        var secret = await CreateSecretAsync();
        var first = await CreateServiceAccountAsync();
        var second = await CreateServiceAccountAsync();
        await _accessPolicyRepository.CreateManyAsync([
            ServiceAccountPolicy(secret.Id, first.Id, read: true, write: true),
            ServiceAccountPolicy(secret.Id, second.Id, read: true, write: true)
        ]);

        await _secretRepository.UpdateAccessPoliciesAsync(new SecretAccessPoliciesUpdates
        {
            SecretId = secret.Id,
            OrganizationId = _organizationId,
            ServiceAccountAccessPolicyUpdates =
            [
                Update(AccessPolicyOperation.Delete, ServiceAccountPolicy(secret.Id, first.Id, read: true, write: true)),
                Update(AccessPolicyOperation.Delete, ServiceAccountPolicy(secret.Id, second.Id, read: true, write: true))
            ]
        }, Requested(secret.Id));

        Assert.Null(await _accessPolicyRepository.GetSecretAccessPoliciesAsync(secret.Id, Guid.NewGuid()));
    }

    [Fact]
    public async Task UpdateAccessPoliciesAsync_StaleDiffRevokingEverything_RevokesGrantsAddedConcurrently()
    {
        var secret = await CreateSecretAsync();
        var original = await CreateServiceAccountAsync();
        var addedConcurrently = await CreateServiceAccountAsync();
        await _accessPolicyRepository.CreateManyAsync([
            ServiceAccountPolicy(secret.Id, original.Id, read: true, write: true),
            ServiceAccountPolicy(secret.Id, addedConcurrently.Id, read: true, write: true)
        ]);

        var applied = await _secretRepository.UpdateAccessPoliciesAsync(new SecretAccessPoliciesUpdates
        {
            SecretId = secret.Id,
            OrganizationId = _organizationId,
            ServiceAccountAccessPolicyUpdates =
            [
                Update(AccessPolicyOperation.Delete, ServiceAccountPolicy(secret.Id, original.Id, read: true, write: true))
            ]
        }, Requested(secret.Id));

        Assert.Null(await _accessPolicyRepository.GetSecretAccessPoliciesAsync(secret.Id, Guid.NewGuid()));
        Assert.Equal(
            new[] { original.Id, addedConcurrently.Id }.Order(),
            applied.ServiceAccountAccessPolicyUpdates
                .Where(u => u.Operation == AccessPolicyOperation.Delete)
                .Select(u => u.AccessPolicy.ServiceAccountId!.Value)
                .Order());
    }

    [Fact]
    public async Task UpdateAccessPoliciesAsync_SecretInTrash_ThrowsNotFoundAndChangesNothing()
    {
        var secret = await CreateSecretAsync();
        var grantee = await CreateServiceAccountAsync();
        await _secretRepository.SoftDeleteManyByIdAsync([secret.Id]);

        await Assert.ThrowsAsync<NotFoundException>(() => _secretRepository.UpdateAccessPoliciesAsync(
            new SecretAccessPoliciesUpdates
            {
                SecretId = secret.Id,
                OrganizationId = _organizationId,
                ServiceAccountAccessPolicyUpdates =
                [
                    Update(AccessPolicyOperation.Create,
                        ServiceAccountPolicy(secret.Id, grantee.Id, read: true, write: true))
                ]
            },
            Requested(secret.Id, ServiceAccountPolicy(secret.Id, grantee.Id, read: true, write: true))));

        Assert.Null(await _accessPolicyRepository.GetSecretAccessPoliciesAsync(secret.Id, Guid.NewGuid()));
    }

    [Fact]
    public async Task UpdateAccessPoliciesAsync_StaleDiffCreatingUnauthorizedGrant_ThrowsConflictAndChangesNothing()
    {
        var secret = await CreateSecretAsync();
        var grantee = await CreateServiceAccountAsync();

        await Assert.ThrowsAsync<ConflictException>(() => _secretRepository.UpdateAccessPoliciesAsync(
            new SecretAccessPoliciesUpdates
            {
                SecretId = secret.Id,
                OrganizationId = _organizationId,
                ServiceAccountAccessPolicyUpdates =
                [
                    Update(AccessPolicyOperation.Update,
                        ServiceAccountPolicy(secret.Id, grantee.Id, read: true, write: false))
                ]
            },
            Requested(secret.Id, ServiceAccountPolicy(secret.Id, grantee.Id, read: true, write: false))));

        Assert.Null(await _accessPolicyRepository.GetSecretAccessPoliciesAsync(secret.Id, Guid.NewGuid()));
    }

    [Fact]
    public async Task UpdateAccessPoliciesAsync_ConsecutiveUpdates_KeepEveryGrantWithoutDuplicates()
    {
        var secret = await CreateSecretAsync();
        var serviceAccounts = new List<ServiceAccount>();
        for (var i = 0; i < 4; i++)
        {
            serviceAccounts.Add(await CreateServiceAccountAsync());
        }

        var requested = new List<ServiceAccountSecretAccessPolicy>();
        foreach (var serviceAccount in serviceAccounts)
        {
            requested.Add(ServiceAccountPolicy(secret.Id, serviceAccount.Id, read: true, write: true));
            await _secretRepository.UpdateAccessPoliciesAsync(new SecretAccessPoliciesUpdates
            {
                SecretId = secret.Id,
                OrganizationId = _organizationId,
                ServiceAccountAccessPolicyUpdates =
                [
                    Update(AccessPolicyOperation.Create,
                        ServiceAccountPolicy(secret.Id, serviceAccount.Id, read: true, write: true))
                ]
            }, Requested(secret.Id, requested.ToArray()));
        }

        var result = await _accessPolicyRepository.GetSecretAccessPoliciesAsync(secret.Id, Guid.NewGuid());
        Assert.NotNull(result);
        Assert.Equal(
            serviceAccounts.Select(s => s.Id).Order(),
            result.ServiceAccountAccessPolicies.Select(p => p.ServiceAccountId!.Value).Order());
    }

    private async Task<Secret> CreateSecretAsync() =>
        await _secretRepository.CreateWithInitialVersionAsync(new Secret
        {
            OrganizationId = _organizationId,
            Key = MockEncryptedString,
            Value = MockEncryptedString,
            Note = MockEncryptedString
        });

    private async Task<ServiceAccount> CreateServiceAccountAsync() =>
        await _serviceAccountRepository.CreateAsync(new ServiceAccount
        {
            OrganizationId = _organizationId,
            Name = MockEncryptedString
        });

    private static ServiceAccountSecretAccessPolicy ServiceAccountPolicy(Guid secretId, Guid serviceAccountId,
        bool read, bool write) =>
        new()
        {
            GrantedSecretId = secretId,
            ServiceAccountId = serviceAccountId,
            Read = read,
            Write = write
        };

    private SecretAccessPolicies Requested(Guid secretId, params ServiceAccountSecretAccessPolicy[] policies) =>
        new(secretId, _organizationId, policies.Cast<BaseAccessPolicy>().ToList());

    private static ServiceAccountSecretAccessPolicyUpdate Update(AccessPolicyOperation operation,
        ServiceAccountSecretAccessPolicy policy) =>
        new() { Operation = operation, AccessPolicy = policy };
}
