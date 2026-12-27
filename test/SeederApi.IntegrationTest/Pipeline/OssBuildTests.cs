using System.Net;
using Bit.Seeder.Models;
using Bit.Seeder.Pipeline;
using Bit.Seeder.Services;
using Bit.SeederApi.IntegrationTest.Fixtures.Hosts;
using Bit.SeederApi.IntegrationTest.Steps;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Pipeline;

/// <summary>
/// Checks the OSS build of the Seeder, which has no Secrets Manager data. The licensed build leaves these tests out.
/// </summary>
public class OssBuildTests : IClassFixture<InPlaySeederApiApplicationFactory>
{
    private readonly InPlaySeederApiApplicationFactory _factory;

    public OssBuildTests(InPlaySeederApiApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Seed_SecretsManagerScene_ReturnsNotFound()
    {
        var response = await _factory.PostSceneRequestAsync(
            Guid.NewGuid().ToString(), "OrganizationProjectScene", new { });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public void RegisterRecipe_PresetWithSecrets_Throws()
    {
        var reader = new SeederStepTestHelpers.StubSeedReader()
            .Add("presets.features.vault", new SeedPreset
            {
                Organization = new SeedPresetOrganization
                {
                    Name = "Acme",
                    Domain = "acme.example",
                    Seats = 10,
                    SecretsManager = new SeedPresetSecretsManager()
                },
                Secrets = new SeedPresetSecrets { Count = 1, Projects = 1 }
            });

        var exception = Assert.Throws<InvalidOperationException>(
            () => PresetLoader.RegisterRecipe("features.vault", reader, new ServiceCollection()));

        Assert.Contains("OSS build", exception.Message);
    }

    [Fact]
    public void ListAvailable_HasNoPresetWithSecrets()
    {
        var reader = new SeedReader();
        var presets = reader.ListAvailable().Where(name => name.StartsWith("presets.")).ToList();

        Assert.NotEmpty(presets);
        Assert.All(presets, name => Assert.Null(reader.Read<SeedPreset>(name).Secrets));
    }

    [Fact]
    public void Read_SecretsManagerPreset_NamesTheOssBuild()
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => new SeedReader().Read<SeedPreset>("presets.features.secrets-manager-enterprise"));

        Assert.Contains("OSS build", exception.Message);
    }
}
