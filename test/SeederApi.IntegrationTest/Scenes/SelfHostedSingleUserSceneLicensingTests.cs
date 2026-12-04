using Bit.Seeder.Scenes;
using Bit.SeederApi.IntegrationTest.ApplicationFactories;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Scenes;

public class SelfHostedSingleUserSceneLicensingTests : IClassFixture<SelfHostedSeederApiApplicationFactory>
{
    private readonly SelfHostedSeederApiApplicationFactory _factory;

    public SelfHostedSingleUserSceneLicensingTests(SelfHostedSeederApiApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task SeedEndpoint_SelfHostedPremiumUser_WithoutSigningCert_SkipsLicenseWithWarning()
    {
        var sceneResult = await _factory.PostSceneAsync(Guid.NewGuid().ToString(), nameof(SingleUserScene), new SingleUserScene.Request
        {
            Email = $"premium-selfhost-{Guid.NewGuid()}@bitwarden.com",
            Password = "asdfasdfasdf",
            Premium = true,
            SelfHosted = true
        });

        Assert.False(sceneResult.GetProperty("premiumLicenseWritten").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(sceneResult.GetProperty("premiumLicenseWarning").GetString()));
    }
}
