using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Bit.Core.SecretsManager.Entities;
using Bit.RustSDK;
using Bit.Seeder.Models;
using Bit.Seeder.Pipeline;
using Bit.Seeder.Steps;
using Xunit;
using static Bit.SeederApi.IntegrationTest.Steps.SeederStepTestHelpers;

namespace Bit.SeederApi.IntegrationTest.Steps;

public class CreateMachineAccountsStepTests
{
    private static readonly Guid _stagingId = Guid.NewGuid();

    private static readonly Guid _runnersId = Guid.NewGuid();

    [Fact]
    public void Execute_EncryptsAccountAndTokenNamesWithTheOrganizationKey()
    {
        var context = ExecuteFixture();
        var orgKey = context.RequireOrgKey();
        var accountNames = context.ServiceAccounts.ToDictionary(a => a.Id, a => Decrypt(a.Name, orgKey));

        Assert.Equal(["ci-deploy", "unused-legacy-agent"], accountNames.Values);
        Assert.Equal(
            [("ci-deploy", "github-actions"), ("ci-deploy", "local-debugging")],
            context.ApiKeys.Select(k => (accountNames[k.ServiceAccountId.GetValueOrDefault()], Decrypt(k.Name, orgKey))));
    }

    [Fact]
    public void Execute_RecordsATokenStringThatMatchesEachStoredApiKey()
    {
        var context = ExecuteFixture();

        Assert.Equal(
            [("ci-deploy", "github-actions"), ("ci-deploy", "local-debugging")],
            context.Registry.AccessTokens.Select(t => (t.MachineAccount, t.Name)));
        Assert.Equal(
            context.ApiKeys.Select(k => (k.Id.ToString(), k.ClientSecretHash)),
            context.Registry.AccessTokens.Select(t => ReadToken(t.Token)));
    }

    [Fact]
    public void Execute_EncryptsTheOrganizationKeyWithTheKeyInEachTokenString()
    {
        var context = ExecuteFixture();
        var orgKey = context.RequireOrgKey();

        Assert.Equal(
            [orgKey, orgKey],
            context.ApiKeys.Zip(context.Registry.AccessTokens, (apiKey, accessToken) =>
            {
                var derivedKey = RustSdkService.DeriveAccessTokenKey(accessToken.Token.Split(':')[1]);
                using var payload = JsonDocument.Parse(Decrypt(apiKey.EncryptedPayload, derivedKey));
                return payload.RootElement.GetProperty("encryptionKey").GetString();
            }));
    }

    [Fact]
    public void Execute_RepeatedGrant_LinksAccountAndProjectOnce()
    {
        var context = ExecuteFixture();
        var accountId = context.Registry.MachineAccountNameToId["ci-deploy"];

        Assert.Equal(
            [(accountId, _runnersId, true, true), (accountId, _stagingId, true, false)],
            context.AccessPolicies
                .Cast<ServiceAccountProjectAccessPolicy>()
                .Select(p => (p.ServiceAccountId, p.GrantedProjectId, p.Read, p.Write)));
    }

    private static SeederContext ExecuteFixture()
    {
        var reader = new StubSeedReader().Add("secrets.api", new SeedSecretCatalog
        {
            Projects = [],
            Secrets = [],
            MachineAccounts =
            [
                new SeedMachineAccount
                {
                    Name = "ci-deploy",
                    AccessTokens =
                    [
                        new SeedAccessToken { Name = "github-actions" },
                        new SeedAccessToken { Name = "local-debugging" }
                    ],
                    Grants =
                    [
                        new SeedMachineAccountGrant { Project = "ci-runners", Write = true },
                        new SeedMachineAccountGrant { Project = "api (staging)" },
                        new SeedMachineAccountGrant { Project = "ci-runners", Write = true }
                    ]
                },
                new SeedMachineAccount { Name = "unused-legacy-agent" }
            ]
        });
        var context = NewContext(new SeederSettings(), reader);
        PreloadOrganization(context);
        context.Registry.ProjectNameToId["ci-runners"] = _runnersId;
        context.Registry.ProjectNameToId["api (staging)"] = _stagingId;

        new CreateMachineAccountsStep("api").Execute(context);

        return context;
    }

    /// <summary>
    /// Splits <c>0.{apiKeyId}.{clientSecret}:{encryptionKey}</c> and hashes the client secret as the server does.
    /// </summary>
    private static (string ApiKeyId, string? ClientSecretHash) ReadToken(string token)
    {
        var parts = token.Split(':')[0].Split('.');
        Assert.Equal("0", parts[0]);

        return (parts[1], Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(parts[2]))));
    }

    private static string Decrypt(string? encrypted, string key)
    {
        Assert.NotNull(encrypted);
        return RustSdkService.DecryptString(encrypted, key);
    }
}
