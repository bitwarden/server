using Bit.RustSDK;
using Bit.Seeder.Models;
using Bit.Seeder.Pipeline;
using Bit.Seeder.SecretsManager.Steps;
using Bit.Seeder.Steps;
using Xunit;
using static Bit.SeederApi.IntegrationTest.Steps.SeederStepTestHelpers;

namespace Bit.SeederApi.IntegrationTest.SecretsManager.Steps;

public class CreateSecretsStepTests
{
    [Fact]
    public void Execute_Fixture_PutsEachSecretInItsNamedProjectOrNone()
    {
        var context = ExecuteFixture();
        var orgKey = context.RequireOrgKey();
        var projectNames = context.Projects.ToDictionary(p => p.Id, p => Decrypt(p.Name, orgKey));
        var projectBySecret = context.ProjectSecrets.ToDictionary(ps => ps.SecretId, ps => projectNames[ps.ProjectId]);

        Assert.Equal(
            [("DATABASE_URL", "api (production)"), ("DATABASE_URL", "api (staging)"), ("LOG_LEVEL", null)],
            context.Secrets.Select(s => (Decrypt(s.Key, orgKey), projectBySecret.GetValueOrDefault(s.Id))));
    }

    [Fact]
    public void Execute_Fixture_EncryptsValueAndNoteWithTheOrganizationKey()
    {
        var context = ExecuteFixture();
        var orgKey = context.RequireOrgKey();

        Assert.Equal(
            [("production-value", "Rotated yearly."), ("staging-value", ""), ("debug", "")],
            context.Secrets.Select(s => (Decrypt(s.Value, orgKey), Decrypt(s.Note, orgKey))));
    }

    [Fact]
    public void Execute_Fixture_GivesEachSecretOneVersionWithItsValueAndRevisionDate()
    {
        var context = ExecuteFixture();

        Assert.Equal(
            context.Secrets.Select(s => (s.Id, s.Value, s.RevisionDate)),
            context.SecretVersions.Select(v => (v.SecretId, (string?)v.Value, v.VersionDate)));
    }

    [Fact]
    public void Execute_SameDomainInTwoOrganizations_GeneratesTheSameSecrets()
    {
        var first = GenerateSecrets("acme.example");

        Assert.Equal(40, first.Count);
        Assert.Equal(first, GenerateSecrets("acme.example"));
        Assert.NotEqual(first, GenerateSecrets("other.example"));
    }

    private static SeederContext ExecuteFixture()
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

        CreateSecretsStep.FromFixture("api").Execute(context);

        return context;
    }

    private static List<(string Key, string Value)> GenerateSecrets(string domain)
    {
        var context = NewContext(new SeederSettings());
        PreloadOrganization(context);
        InitGeneratorStep.FromDomain(domain).Execute(context);

        CreateSecretsStep.FromCounts(count: 40, projects: 3).Execute(context);

        var orgKey = context.RequireOrgKey();
        return context.Secrets.Select(s => (Decrypt(s.Key, orgKey), Decrypt(s.Value, orgKey))).ToList();
    }

    private static string Decrypt(string? encrypted, string orgKey)
    {
        Assert.NotNull(encrypted);
        return RustSdkService.DecryptString(encrypted, orgKey);
    }
}
