using System.Net;
using System.Text.Json;
using Bit.Core.Billing.Enums;
using Bit.Infrastructure.EntityFramework.SecretsManager.Models;
using Bit.Seeder.Scenes;
using Bit.Seeder.SecretsManager.Factories;
using Bit.Seeder.SecretsManager.Scenes;
using Bit.SeederApi.IntegrationTest.Crypto;
using Bit.SeederApi.IntegrationTest.Fixtures.Hosts;
using Bit.SeederApi.Models.Request;
using Bit.SeederApi.Models.Response;
using Bit.Test.Common.Helpers;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.SecretsManager.Scenes;

/// <summary>
/// Exercises the Secrets Manager seeder scenes end-to-end through POST /seed: seed an SM-enabled org,
/// then create a project, a secret linked to that project, a service account, and access policies. Verifies
/// real rows persist (via the real commercial EF repositories, not the Noops) and that encrypted fields
/// round-trip under the organization key.
/// </summary>
public class SecretsManagerSceneTests : IClassFixture<InPlaySeederApiApplicationFactory>, IAsyncLifetime
{
    private readonly HttpClient _client;
    private readonly InPlaySeederApiApplicationFactory _factory;

    public SecretsManagerSceneTests(InPlaySeederApiApplicationFactory factory)
    {
        _factory = factory;
        _client = _factory.CreateAuthenticatedClient();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        _client.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task SecretsManagerScenes_SeedProjectSecretServiceAccountAndAccessPolicies()
    {
        var playId = Guid.NewGuid().ToString();

        var ownerUserId = await SeedUserAsync(playId);
        var (organizationId, orgUserId, organizationKeyB64) = await SeedSmOrganizationAsync(playId, ownerUserId);

        var projectResult = await PostSceneAsync(playId, nameof(OrganizationProjectScene), new OrganizationProjectScene.Request
        {
            OrganizationId = organizationId,
            OrganizationKeyB64 = organizationKeyB64,
            Name = "Production"
        });
        var projectId = projectResult.GetProperty("projectId").GetGuid();

        var secretResult = await PostSceneAsync(playId, nameof(OrganizationSecretScene), new OrganizationSecretScene.Request
        {
            OrganizationId = organizationId,
            OrganizationKeyB64 = organizationKeyB64,
            Key = "DB_PASSWORD",
            Value = "s3cret",
            Note = "primary database",
            ProjectIds = [projectId]
        });
        var secretId = secretResult.GetProperty("secretId").GetGuid();

        var serviceAccountResult = await PostSceneAsync(playId, nameof(OrganizationServiceAccountScene), new OrganizationServiceAccountScene.Request
        {
            OrganizationId = organizationId,
            OrganizationKeyB64 = organizationKeyB64,
            Name = "CI Runner"
        });
        var serviceAccountId = serviceAccountResult.GetProperty("serviceAccountId").GetGuid();

        var accessPolicyResult = await PostSceneAsync(playId, nameof(OrganizationAccessPolicyScene), new OrganizationAccessPolicyScene.Request
        {
            OrganizationId = organizationId,
            Grants =
            [
                new OrganizationAccessPolicyScene.Grant
                {
                    GranteeType = AccessPolicySeeder.GranteeType.OrganizationUser,
                    GranteeId = orgUserId,
                    GrantableType = AccessPolicySeeder.GrantableType.Project,
                    GrantableId = projectId,
                    Read = true,
                    Write = true
                },
                new OrganizationAccessPolicyScene.Grant
                {
                    GranteeType = AccessPolicySeeder.GranteeType.ServiceAccount,
                    GranteeId = serviceAccountId,
                    GrantableType = AccessPolicySeeder.GrantableType.Project,
                    GrantableId = projectId,
                    Read = true,
                    Write = false
                }
            ]
        });
        Assert.Equal(2, accessPolicyResult.GetProperty("count").GetInt32());
        Assert.Equal(2, accessPolicyResult.GetProperty("accessPolicyIds").EnumerateArray().Count());

        var organization = await _factory.Data.ReadAsync(db => db.Organizations.SingleAsync(o => o.Id == organizationId));
        using var secretsManagerCryptoClient = await SecretsManagerCryptoClientFactory.CreateAsync(
            organization, organizationKeyB64);

        var project = await _factory.Data.ReadAsync(db => db.Project.SingleAsync(p => p.Id == projectId));
        Assert.Equal(organizationId, project.OrganizationId);
        Assert.Equal("Production", secretsManagerCryptoClient.DecryptProject(ServerResponses.ForProject(project)).Name);

        var secret = await _factory.Data.ReadAsync(db =>
            db.Secret.Include(s => s.Projects).SingleAsync(s => s.Id == secretId));
        Assert.Equal(organizationId, secret.OrganizationId);
        var decryptedSecret = secretsManagerCryptoClient.DecryptSecret(ServerResponses.ForSecret(secret));
        Assert.Equal(
            ("DB_PASSWORD", "s3cret", "primary database"),
            (decryptedSecret.Key, decryptedSecret.Value, decryptedSecret.Note));
        Assert.Contains(secret.Projects!, p => p.Id == projectId);

        var serviceAccount = await _factory.Data.ReadAsync(db =>
            db.ServiceAccount.SingleAsync(sa => sa.Id == serviceAccountId));
        Assert.Equal(organizationId, serviceAccount.OrganizationId);
        Assert.Equal(
            "CI Runner",
            secretsManagerCryptoClient.DecryptServiceAccount(ServerResponses.ForServiceAccount(serviceAccount)).Name);

        var userPolicy = await GetUserProjectAccessPolicyAsync(orgUserId, projectId);
        Assert.True(userPolicy.Read);
        Assert.True(userPolicy.Write);

        var serviceAccountPolicy = await _factory.Data.ReadAsync(db =>
            db.ServiceAccountProjectAccessPolicy.SingleAsync(ap =>
                ap.ServiceAccountId == serviceAccountId && ap.GrantedProjectId == projectId));
        Assert.True(serviceAccountPolicy.Read);
        Assert.False(serviceAccountPolicy.Write);
    }

    [Fact]
    public async Task OrganizationAccessTokenScene_CreatesTokenForServiceAccount()
    {
        var playId = Guid.NewGuid().ToString();

        var ownerUserId = await SeedUserAsync(playId);
        var (organizationId, _, organizationKeyB64) = await SeedSmOrganizationAsync(playId, ownerUserId);

        var serviceAccountResult = await PostSceneAsync(playId, nameof(OrganizationServiceAccountScene), new OrganizationServiceAccountScene.Request
        {
            OrganizationId = organizationId,
            OrganizationKeyB64 = organizationKeyB64,
            Name = "CI Runner"
        });
        var serviceAccountId = serviceAccountResult.GetProperty("serviceAccountId").GetGuid();

        var accessTokenResult = await PostSceneAsync(playId, nameof(OrganizationAccessTokenScene), new OrganizationAccessTokenScene.Request
        {
            OrganizationId = organizationId,
            OrganizationKeyB64 = organizationKeyB64,
            ServiceAccountId = serviceAccountId,
            Name = "deploy token"
        });

        var accessToken = accessTokenResult.GetProperty("accessToken").GetString()!;
        var apiKeyId = accessTokenResult.GetProperty("apiKeyId").GetGuid();

        Assert.Matches(@"^0\.[0-9a-f-]{36}\.[A-Za-z0-9]{30}:[A-Za-z0-9+/=]+$", accessToken);
        Assert.Equal(apiKeyId, Guid.Parse(accessToken.Split(':')[0].Split('.')[1]));

        var apiKey = await _factory.Data.ReadAsync(db => db.ApiKeys.SingleAsync(k => k.Id == apiKeyId));
        Assert.Equal(serviceAccountId, apiKey.ServiceAccountId);
        Assert.Equal("[\"api.secrets\"]", apiKey.Scope);

        var organization = await _factory.Data.ReadAsync(db => db.Organizations.SingleAsync(o => o.Id == organizationId));
        using var secretsManagerCryptoClient = await SecretsManagerCryptoClientFactory.CreateAsync(
            organization, organizationKeyB64);
        Assert.Equal("deploy token", DecryptWithOrganizationKey(apiKey.Name));
        Assert.Equal(64, Convert.FromBase64String(DecryptWithOrganizationKey(apiKey.Key)).Length);
        Assert.StartsWith("2.", apiKey.EncryptedPayload);

        // A service account name is encrypted with the organization key, so this decrypts any value with that key.
        string DecryptWithOrganizationKey(string encrypted) => secretsManagerCryptoClient.DecryptServiceAccount(
            ServerResponses.ForServiceAccount(new ServiceAccount { OrganizationId = organizationId, Name = encrypted })).Name;
    }

    [Fact]
    public async Task OrganizationAccessTokenScene_ServiceAccountNotInOrganization_ReturnsBadRequest()
    {
        var playId = Guid.NewGuid().ToString();

        var ownerUserId = await SeedUserAsync(playId);
        var (organizationId, _, organizationKeyB64) = await SeedSmOrganizationAsync(playId, ownerUserId);

        var missingServiceAccountId = Guid.NewGuid();

        var response = await _client.PostAsJsonAsync("/seed", new SeedRequestModel
        {
            Template = nameof(OrganizationAccessTokenScene),
            Arguments = JsonSerializer.SerializeToElement(new OrganizationAccessTokenScene.Request
            {
                OrganizationId = organizationId,
                OrganizationKeyB64 = organizationKeyB64,
                ServiceAccountId = missingServiceAccountId,
                Name = "deploy token"
            })
        }, playId);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("not in organization", body);

        Assert.False(await _factory.Data.ReadAsync(db =>
            db.ApiKeys.AnyAsync(k => k.ServiceAccountId == missingServiceAccountId)));
    }

    [Fact]
    public async Task OrganizationSecretScene_ProjectNotInOrganization_ReturnsBadRequest()
    {
        var playId = Guid.NewGuid().ToString();

        var ownerUserId = await SeedUserAsync(playId);
        var (organizationId, _, organizationKeyB64) = await SeedSmOrganizationAsync(playId, ownerUserId);

        var response = await _client.PostAsJsonAsync("/seed", new SeedRequestModel
        {
            Template = nameof(OrganizationSecretScene),
            Arguments = JsonSerializer.SerializeToElement(new OrganizationSecretScene.Request
            {
                OrganizationId = organizationId,
                OrganizationKeyB64 = organizationKeyB64,
                Key = "DB_PASSWORD",
                Value = "s3cret",
                ProjectIds = [Guid.NewGuid()]
            })
        }, playId);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("not in organization", body);

        Assert.False(await _factory.Data.ReadAsync(db => db.Secret.AnyAsync(s => s.OrganizationId == organizationId)));
    }

    [Fact]
    public async Task OrganizationAccessPolicyScene_GrantableNotInOrganization_ReturnsBadRequest()
    {
        var playId = Guid.NewGuid().ToString();

        var ownerUserId = await SeedUserAsync(playId);
        var (organizationId, orgUserId, _) = await SeedSmOrganizationAsync(playId, ownerUserId);

        var response = await _client.PostAsJsonAsync("/seed", new SeedRequestModel
        {
            Template = nameof(OrganizationAccessPolicyScene),
            Arguments = JsonSerializer.SerializeToElement(new OrganizationAccessPolicyScene.Request
            {
                OrganizationId = organizationId,
                Grants =
                [
                    new OrganizationAccessPolicyScene.Grant
                    {
                        GranteeType = AccessPolicySeeder.GranteeType.OrganizationUser,
                        GranteeId = orgUserId,
                        GrantableType = AccessPolicySeeder.GrantableType.Project,
                        GrantableId = Guid.NewGuid()
                    }
                ]
            })
        }, playId);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("not in organization", body);

        Assert.False(await _factory.Data.ReadAsync(db =>
            db.UserProjectAccessPolicy.AnyAsync(ap => ap.OrganizationUserId == orgUserId)));
    }

    [Fact]
    public async Task OrganizationAccessPolicyScene_GranteeNotInOrganization_ReturnsBadRequest()
    {
        var playId = Guid.NewGuid().ToString();

        var ownerUserId = await SeedUserAsync(playId);
        var (organizationId, _, organizationKeyB64) = await SeedSmOrganizationAsync(playId, ownerUserId);

        var projectResult = await PostSceneAsync(playId, nameof(OrganizationProjectScene), new OrganizationProjectScene.Request
        {
            OrganizationId = organizationId,
            OrganizationKeyB64 = organizationKeyB64,
            Name = "Production"
        });
        var projectId = projectResult.GetProperty("projectId").GetGuid();

        var response = await _client.PostAsJsonAsync("/seed", new SeedRequestModel
        {
            Template = nameof(OrganizationAccessPolicyScene),
            Arguments = JsonSerializer.SerializeToElement(new OrganizationAccessPolicyScene.Request
            {
                OrganizationId = organizationId,
                Grants =
                [
                    new OrganizationAccessPolicyScene.Grant
                    {
                        GranteeType = AccessPolicySeeder.GranteeType.OrganizationUser,
                        GranteeId = Guid.NewGuid(),
                        GrantableType = AccessPolicySeeder.GrantableType.Project,
                        GrantableId = projectId
                    }
                ]
            })
        }, playId);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("not in organization", body);

        Assert.False(await _factory.Data.ReadAsync(db =>
            db.UserProjectAccessPolicy.AnyAsync(ap => ap.GrantedProjectId == projectId)));
    }

    [Fact]
    public async Task OrganizationAccessPolicyScene_GroupGranteeNotInOrganization_ReturnsBadRequest()
    {
        var playId = Guid.NewGuid().ToString();

        var ownerUserId = await SeedUserAsync(playId);
        var (organizationId, _, organizationKeyB64) = await SeedSmOrganizationAsync(playId, ownerUserId);

        var projectResult = await PostSceneAsync(playId, nameof(OrganizationProjectScene), new OrganizationProjectScene.Request
        {
            OrganizationId = organizationId,
            OrganizationKeyB64 = organizationKeyB64,
            Name = "Production"
        });
        var projectId = projectResult.GetProperty("projectId").GetGuid();

        var response = await _client.PostAsJsonAsync("/seed", new SeedRequestModel
        {
            Template = nameof(OrganizationAccessPolicyScene),
            Arguments = JsonSerializer.SerializeToElement(new OrganizationAccessPolicyScene.Request
            {
                OrganizationId = organizationId,
                Grants =
                [
                    new OrganizationAccessPolicyScene.Grant
                    {
                        GranteeType = AccessPolicySeeder.GranteeType.Group,
                        GranteeId = Guid.NewGuid(),
                        GrantableType = AccessPolicySeeder.GrantableType.Project,
                        GrantableId = projectId
                    }
                ]
            })
        }, playId);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("not in organization", body);

        Assert.False(await _factory.Data.ReadAsync(db =>
            db.GroupProjectAccessPolicy.AnyAsync(ap => ap.GrantedProjectId == projectId)));
    }

    [Fact]
    public async Task OrganizationAccessPolicyScene_DuplicateIdenticalGrants_CreatesPolicyOnce()
    {
        var playId = Guid.NewGuid().ToString();

        var ownerUserId = await SeedUserAsync(playId);
        var (organizationId, orgUserId, organizationKeyB64) = await SeedSmOrganizationAsync(playId, ownerUserId);
        var projectId = await SeedProjectAsync(playId, organizationId, organizationKeyB64);

        var result = await PostSceneAsync(playId, nameof(OrganizationAccessPolicyScene), new OrganizationAccessPolicyScene.Request
        {
            OrganizationId = organizationId,
            Grants = [UserProjectGrant(orgUserId, projectId, write: true), UserProjectGrant(orgUserId, projectId, write: true)]
        });
        Assert.Equal(1, result.GetProperty("count").GetInt32());

        var policy = await GetUserProjectAccessPolicyAsync(orgUserId, projectId);
        Assert.True(policy.Read);
        Assert.True(policy.Write);
    }

    private static OrganizationAccessPolicyScene.Grant UserProjectGrant(
        Guid orgUserId, Guid projectId, bool write = false) =>
        new()
        {
            GranteeType = AccessPolicySeeder.GranteeType.OrganizationUser,
            GranteeId = orgUserId,
            GrantableType = AccessPolicySeeder.GrantableType.Project,
            GrantableId = projectId,
            Read = true,
            Write = write
        };

    private async Task<Guid> SeedProjectAsync(string playId, Guid organizationId, string organizationKeyB64)
    {
        var result = await PostSceneAsync(playId, nameof(OrganizationProjectScene), new OrganizationProjectScene.Request
        {
            OrganizationId = organizationId,
            OrganizationKeyB64 = organizationKeyB64,
            Name = "Production"
        });

        return result.GetProperty("projectId").GetGuid();
    }

    private async Task<Guid> SeedUserAsync(string playId) => (await _factory.SeedUserAsync(playId)).UserId;

    private async Task<(Guid OrganizationId, Guid OrgUserId, string OrganizationKeyB64)> SeedSmOrganizationAsync(
        string playId, Guid ownerUserId)
    {
        var result = await PostSceneAsync(playId, "SingleOrganizationScene", new SingleOrganizationScene.Request
        {
            OwnerUserId = ownerUserId,
            PlanType = PlanType.EnterpriseAnnually,
            Name = "SM Org",
            Domain = $"sm-{Guid.NewGuid():N}.example.com",
            Seats = 10,
            EnableSecretsManager = true,
            SmSeats = 10,
            SmServiceAccounts = 10
        });

        return (result.GetProperty("organizationId").GetGuid(),
            result.GetProperty("organizationUserId").GetGuid(),
            result.GetProperty("organizationKeyB64").GetString()!);
    }

    private async Task<JsonElement> PostSceneAsync<TRequest>(string playId, string template, TRequest arguments)
    {
        var response = await _client.PostAsJsonAsync("/seed", new SeedRequestModel
        {
            Template = template,
            Arguments = JsonSerializer.SerializeToElement(arguments)
        }, playId);

        await Assert.SuccessResponseAsync(response);

        var model = await response.Content.ReadFromJsonAsync<SceneResponseModel>();
        Assert.NotNull(model);
        Assert.NotNull(model!.Result);
        return (JsonElement)model.Result!;
    }

    private Task<UserProjectAccessPolicy> GetUserProjectAccessPolicyAsync(Guid organizationUserId, Guid projectId) =>
        _factory.Data.ReadAsync(db => db.UserProjectAccessPolicy.SingleAsync(ap =>
            ap.OrganizationUserId == organizationUserId && ap.GrantedProjectId == projectId));
}
