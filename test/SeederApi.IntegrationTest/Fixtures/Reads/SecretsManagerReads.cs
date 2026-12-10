using Bit.Infrastructure.EntityFramework.SecretsManager.Models;
using Microsoft.EntityFrameworkCore;
using Secret = Bit.Infrastructure.EntityFramework.SecretsManager.Models.Secret;

namespace Bit.SeederApi.IntegrationTest.Fixtures.Reads;

/// <summary>
/// Reads the rows the SeederApi host stored for Secrets Manager projects, secrets, service accounts, access policies and API keys.
/// </summary>
internal sealed class SecretsManagerReads(SeededDataSource dataSource)
{
    internal Task<Project> GetProjectAsync(Guid projectId) =>
        dataSource.QueryAsync(db => db.Project.SingleAsync(p => p.Id == projectId));

    internal Task<Secret> GetSecretWithProjectsAsync(Guid secretId) =>
        dataSource.QueryAsync(db => db.Secret.Include(s => s.Projects).SingleAsync(s => s.Id == secretId));

    internal Task<ServiceAccount> GetServiceAccountAsync(Guid serviceAccountId) =>
        dataSource.QueryAsync(db => db.ServiceAccount.SingleAsync(sa => sa.Id == serviceAccountId));

    internal Task<UserProjectAccessPolicy> GetUserProjectAccessPolicyAsync(Guid organizationUserId, Guid projectId) =>
        dataSource.QueryAsync(db => db.UserProjectAccessPolicy.SingleAsync(ap =>
            ap.OrganizationUserId == organizationUserId && ap.GrantedProjectId == projectId));

    internal Task<ServiceAccountProjectAccessPolicy> GetServiceAccountProjectAccessPolicyAsync(
        Guid serviceAccountId, Guid projectId) =>
        dataSource.QueryAsync(db => db.ServiceAccountProjectAccessPolicy.SingleAsync(ap =>
            ap.ServiceAccountId == serviceAccountId && ap.GrantedProjectId == projectId));

    internal Task<ApiKey> GetApiKeyAsync(Guid apiKeyId) =>
        dataSource.QueryAsync(db => db.ApiKeys.SingleAsync(k => k.Id == apiKeyId));

    internal Task<int> CountApiKeysAsync(Guid apiKeyId) =>
        dataSource.QueryAsync(db => db.ApiKeys.CountAsync(k => k.Id == apiKeyId));

    internal Task<bool> ServiceAccountHasApiKeyAsync(Guid serviceAccountId) =>
        dataSource.QueryAsync(db => db.ApiKeys.AnyAsync(k => k.ServiceAccountId == serviceAccountId));

    internal Task<bool> OrganizationHasSecretsAsync(Guid organizationId) =>
        dataSource.QueryAsync(db => db.Secret.AnyAsync(s => s.OrganizationId == organizationId));

    internal Task<bool> OrganizationUserHasProjectAccessPolicyAsync(Guid organizationUserId) =>
        dataSource.QueryAsync(db => db.UserProjectAccessPolicy.AnyAsync(ap => ap.OrganizationUserId == organizationUserId));

    internal Task<bool> ProjectHasUserAccessPolicyAsync(Guid projectId) =>
        dataSource.QueryAsync(db => db.UserProjectAccessPolicy.AnyAsync(ap => ap.GrantedProjectId == projectId));

    internal Task<bool> ProjectHasGroupAccessPolicyAsync(Guid projectId) =>
        dataSource.QueryAsync(db => db.GroupProjectAccessPolicy.AnyAsync(ap => ap.GrantedProjectId == projectId));
}
