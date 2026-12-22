using Bit.Pam;
using Bit.Pam.Enums;
using Bit.Seeder.Options;
using Bit.Seeder.Scenes;
using Bit.SeederApi.IntegrationTest.Fixtures;
using Bit.SeederApi.IntegrationTest.Fixtures.Hosts;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Scenes;

/// <summary>
/// Checks the seeded rotation rows by what the server derives from what the real EF repositories persist.
/// </summary>
public class RotationSceneTests : IClassFixture<InPlaySeederApiApplicationFactory>
{
    private readonly InPlaySeederApiApplicationFactory _factory;

    public RotationSceneTests(InPlaySeederApiApplicationFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData(PamTargetSystemMethod.Automatic)]
    [InlineData(PamTargetSystemMethod.Manual)]
    public async Task ManagedCredentialScene_OnEachTargetSystemFlow_IsEnabledAndNeverRotated(
        PamTargetSystemMethod method)
    {
        var playId = Guid.NewGuid().ToString();
        var organization = await SeedPamOrganizationAsync(playId);
        var targetSystemId = await SeedTargetSystemAsync(playId, organization, method);
        var cipher = await _factory.PostSceneAsync(playId, nameof(OrganizationLoginCipherScene),
            new OrganizationLoginCipherScene.Request
            {
                UserId = organization.Owner.UserId,
                OrganizationId = organization.OrganizationId,
                OrganizationKeyB64 = organization.OrganizationKeyB64,
                Name = "Production database"
            });

        var result = await _factory.PostSceneAsync(playId, nameof(OrganizationManagedCredentialScene),
            new OrganizationManagedCredentialScene.Request
            {
                OrganizationId = organization.OrganizationId,
                CipherId = cipher.GetProperty("cipherId").GetGuid(),
                TargetSystemId = targetSystemId
            });

        var rotationConfigId = result.GetProperty("rotationConfigId").GetGuid();
        var config = await _factory.Data.ReadAsync(db =>
            db.PamRotationConfigs.SingleAsync(c => c.Id == rotationConfigId));
        var target = await _factory.Data.ReadAsync(db => db.PamTargetSystems.SingleAsync(t => t.Id == targetSystemId));
        var now = DateTime.UtcNow;
        Assert.Equal((method, PamTargetSystemStatus.Active), (target.Method, target.Status));
        Assert.True(config.Enabled);
        Assert.Null(config.LastRotationDate);
        Assert.False(PamRotationRules.AwaitingManualRotation(config, method, now));
        Assert.Equal(method == PamTargetSystemMethod.Automatic,
            PamRotationRules.CanOffer(config, method, target.Status));
    }

    private Task<SeededOrganization> SeedPamOrganizationAsync(string playId) =>
        _factory.SeedOrganizationAsync(playId, new OrganizationOverrides { UsePam = true });

    private async Task<Guid> SeedTargetSystemAsync(string playId, SeededOrganization organization,
        PamTargetSystemMethod method)
    {
        var result = method == PamTargetSystemMethod.Automatic
            ? await _factory.PostSceneAsync(playId, nameof(OrganizationAutomaticTargetSystemScene),
                new OrganizationAutomaticTargetSystemScene.Request
                {
                    OrganizationId = organization.OrganizationId,
                    Name = "Entra"
                })
            : await _factory.PostSceneAsync(playId, nameof(OrganizationManualTargetSystemScene),
                new OrganizationManualTargetSystemScene.Request
                {
                    OrganizationId = organization.OrganizationId,
                    Name = "Mainframe"
                });
        return result.GetProperty("targetSystemId").GetGuid();
    }
}
