using Bit.Seeder.Models;
using Bit.Seeder.Pipeline;
using Bit.Seeder.Sdk;
using Bit.Seeder.SecretsManager.Factories;
using Bit.Seeder.SecretsManager.Steps;
using Bit.Seeder.Steps;
using Bit.SeederApi.IntegrationTest.Crypto;
using Xunit;
using static Bit.SeederApi.IntegrationTest.Steps.SeederStepTestHelpers;

namespace Bit.SeederApi.IntegrationTest.SecretsManager.Steps;

public class CreateSecretsStepTests
{
    [Fact]
    public async Task Execute_Fixture_PutsEachSecretInItsNamedProjectOrNone()
    {
        var context = await ExecuteFixtureAsync();
        using var secretsManagerCryptoClient = await CreateSecretsManagerCryptoClientAsync(context);
        var projectNames = context.Projects.ToDictionary(
            p => p.Id, p => secretsManagerCryptoClient.DecryptProject(ServerResponses.ForProject(p)).Name);
        var projectBySecret = context.ProjectSecrets.ToDictionary(ps => ps.SecretId, ps => projectNames[ps.ProjectId]);

        Assert.Equal(
            [("DATABASE_URL", "api (production)"), ("DATABASE_URL", "api (staging)"), ("LOG_LEVEL", null)],
            DecryptSecrets(context, secretsManagerCryptoClient)
                .Select(s => (s.Key, projectBySecret.GetValueOrDefault(Guid.Parse(s.Id)))));
    }

    [Fact]
    public async Task Execute_Fixture_EncryptsValueAndNoteWithTheOrganizationKey()
    {
        var context = await ExecuteFixtureAsync();
        using var secretsManagerCryptoClient = await CreateSecretsManagerCryptoClientAsync(context);

        Assert.Equal(
            [("production-value", "Rotated yearly."), ("staging-value", ""), ("debug", "")],
            DecryptSecrets(context, secretsManagerCryptoClient).Select(s => (s.Value, s.Note)));
    }

    [Fact]
    public async Task Execute_Fixture_GivesEachSecretOneVersionWithItsValueAndRevisionDate()
    {
        var context = await ExecuteFixtureAsync();

        Assert.Equal(
            context.Secrets.Select(s => (s.Id, s.Value, s.RevisionDate)),
            context.SecretVersions.Select(v => (v.SecretId, (string?)v.Value, v.VersionDate)));
    }

    [Fact]
    public async Task Execute_SameDomainInTwoOrganizations_GeneratesTheSameSecrets()
    {
        var first = await GenerateSecretsAsync("acme.example");

        Assert.Equal(40, first.Count);
        Assert.Equal(first, await GenerateSecretsAsync("acme.example"));
        Assert.NotEqual(first, await GenerateSecretsAsync("other.example"));
    }

    private static async Task<SeederContext> ExecuteFixtureAsync()
    {
        var reader = new StubSeedReader().Add("secrets.api", new SeedSecretCatalog
        {
            Projects = [new SeedProject { Name = "api (staging)" }, new SeedProject { Name = "api (production)" }],
            Secrets =
            [
                new SeedSecret
                {
                    Key = "DATABASE_URL", Value = "production-value", Note = "Rotated yearly.", Project = "api (production)"
                },
                new SeedSecret { Key = "DATABASE_URL", Value = "staging-value", Project = "api (staging)" },
                new SeedSecret { Key = "LOG_LEVEL", Value = "debug" }
            ]
        });
        var context = NewContext(new SeederSettings(), reader);
        PreloadOrganization(context);

        await CreateSecretsStep.FromFixture("api").ExecuteAsync(context);

        return context;
    }

    private static async Task<List<(string Key, string Value)>> GenerateSecretsAsync(string domain)
    {
        var context = NewContext(new SeederSettings());
        PreloadOrganization(context);
        InitGeneratorStep.FromDomain(domain).Execute(context);

        await CreateSecretsStep.FromCounts(count: 40, projects: 3).ExecuteAsync(context);

        using var secretsManagerCryptoClient = await CreateSecretsManagerCryptoClientAsync(context);
        return DecryptSecrets(context, secretsManagerCryptoClient).Select(s => (s.Key, s.Value)).ToList();
    }

    private static Task<SecretsManagerCryptoClient> CreateSecretsManagerCryptoClientAsync(SeederContext context) =>
        SecretsManagerCryptoClientFactory.CreateAsync(context.RequireOrganization(), context.RequireOrgKey());

    private static List<SecretResponse> DecryptSecrets(
        SeederContext context, SecretsManagerCryptoClient secretsManagerCryptoClient) =>
        context.Secrets.Select(s => secretsManagerCryptoClient.DecryptSecret(ServerResponses.ForSecret(s))).ToList();
}
