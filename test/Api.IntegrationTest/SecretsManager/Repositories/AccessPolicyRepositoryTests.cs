using Bit.Api.IntegrationTest.Factories;
using Bit.Api.IntegrationTest.SecretsManager.Helpers;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.Entities;
using Bit.Core.Exceptions;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.Enums.AccessPolicies;
using Bit.Core.SecretsManager.Models.Data;
using Bit.Core.SecretsManager.Models.Data.AccessPolicyUpdates;
using Bit.Core.SecretsManager.Repositories;
using Xunit;

namespace Bit.Api.IntegrationTest.SecretsManager.Repositories;

public class AccessPolicyRepositoryTests : IClassFixture<ApiApplicationFactory>, IAsyncLifetime
{
    private const string _mockEncryptedString =
        "2.3Uk+WNBIoU5xzmVFNcoWzz==|1MsPIYuRfdOHfu/0uY6H2Q==|/98sp4wb6pHP1VTZ9JcNCYgQjEUMFPlqJgCwRk1YXKg=";

    private readonly IAccessPolicyRepository _accessPolicyRepository;
    private readonly ApiApplicationFactory _factory;
    private readonly IProjectRepository _projectRepository;
    private readonly IServiceAccountRepository _serviceAccountRepository;
    private Organization _organization = null!;

    public AccessPolicyRepositoryTests(ApiApplicationFactory factory)
    {
        _factory = factory;
        _accessPolicyRepository = factory.GetService<IAccessPolicyRepository>();
        _projectRepository = factory.GetService<IProjectRepository>();
        _serviceAccountRepository = factory.GetService<IServiceAccountRepository>();
    }

    public async Task InitializeAsync()
    {
        var email = $"integration-test{Guid.NewGuid()}@bitwarden.com";
        await _factory.LoginWithNewAccount(email);
        var helper = new SecretsManagerOrganizationHelper(_factory, email);
        (_organization, _) = await helper.Initialize(true, true, true);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task UpdateFromBothSides_SamePair_KeepsSinglePolicy()
    {
        var project = await _projectRepository.CreateAsync(
            new Project { OrganizationId = _organization.Id, Name = _mockEncryptedString });
        var serviceAccount = await _serviceAccountRepository.CreateAsync(
            new ServiceAccount { OrganizationId = _organization.Id, Name = _mockEncryptedString });

        ServiceAccountProjectAccessPolicyUpdate Update(AccessPolicyOperation operation, bool write) => new()
        {
            Operation = operation,
            AccessPolicy = new ServiceAccountProjectAccessPolicy
            {
                GrantedProjectId = project.Id,
                ServiceAccountId = serviceAccount.Id,
                Read = true,
                Write = write
            }
        };

        await _accessPolicyRepository.UpdateProjectServiceAccountsAccessPoliciesAsync(
            new ProjectServiceAccountsAccessPoliciesUpdates
            {
                ProjectId = project.Id,
                OrganizationId = _organization.Id,
                ServiceAccountAccessPolicyUpdates = [Update(AccessPolicyOperation.Create, false)]
            });
        await _accessPolicyRepository.UpdateServiceAccountGrantedPoliciesAsync(
            new ServiceAccountGrantedPoliciesUpdates
            {
                ServiceAccountId = serviceAccount.Id,
                OrganizationId = _organization.Id,
                ProjectGrantedPolicyUpdates = [Update(AccessPolicyOperation.Update, true)]
            });

        var policies = await _accessPolicyRepository.GetServiceAccountGrantedPoliciesAsync(serviceAccount.Id);

        Assert.NotNull(policies);
        var policy = Assert.Single(policies.ProjectGrantedPolicies);
        Assert.True(policy.Write);

        await _accessPolicyRepository.UpdateProjectServiceAccountsAccessPoliciesAsync(
            new ProjectServiceAccountsAccessPoliciesUpdates
            {
                ProjectId = project.Id,
                OrganizationId = _organization.Id,
                ServiceAccountAccessPolicyUpdates = [Update(AccessPolicyOperation.Delete, true)]
            });

        Assert.Null(await _accessPolicyRepository.GetServiceAccountGrantedPoliciesAsync(serviceAccount.Id));
    }

    [Fact]
    public async Task UpdateServiceAccountGrantedPolicies_MissingServiceAccount_ThrowsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() =>
            _accessPolicyRepository.UpdateServiceAccountGrantedPoliciesAsync(
                new ServiceAccountGrantedPoliciesUpdates
                {
                    ServiceAccountId = Guid.NewGuid(),
                    OrganizationId = _organization.Id
                }));
    }

    [Fact]
    public async Task UpdateProjectServiceAccountsAccessPolicies_MissingProject_ThrowsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(() =>
            _accessPolicyRepository.UpdateProjectServiceAccountsAccessPoliciesAsync(
                new ProjectServiceAccountsAccessPoliciesUpdates
                {
                    ProjectId = Guid.NewGuid(),
                    OrganizationId = _organization.Id
                }));
    }
}
