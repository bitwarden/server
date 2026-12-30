using System.Net;
using Bit.Seeder.Scenes;
using Bit.SeederApi.IntegrationTest.Fixtures.Hosts;
using Bit.Test.Common.Helpers;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Scenes;

public class PresetSceneTests : IClassFixture<InPlaySeederApiApplicationFactory>
{
    private readonly InPlaySeederApiApplicationFactory _factory;

    public PresetSceneTests(InPlaySeederApiApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task DeletePlay_OrganizationPreset_RemovesOrganizationAndEveryUser()
    {
        var playId = Guid.NewGuid().ToString();
        var result = await _factory.PostSceneAsync(playId, nameof(PresetScene),
            new PresetScene.Request { PresetName = "features.policy-enterprise" });
        var organizationId = result.GetProperty("organizationId").GetGuid();
        var userIds = await _factory.Data.ReadAsync(db => db.OrganizationUsers
            .Where(ou => ou.OrganizationId == organizationId)
            .Select(ou => ou.UserId)
            .ToListAsync());
        Assert.Equal(10, userIds.Count);
        using var client = _factory.CreateAuthenticatedClient();

        var response = await client.DeleteAsync($"/seed/{playId}");

        await Assert.SuccessResponseAsync(response);
        Assert.False(await _factory.Data.ReadAsync(db => db.Organizations.AnyAsync(o => o.Id == organizationId)));
        Assert.False(await _factory.Data.ReadAsync(db => db.Users.AnyAsync(u => userIds.Contains(u.Id))));
    }

    [Fact]
    public async Task SeedAsync_UnmangledPresetTwice_RejectsRepeatAndWritesNothing()
    {
        var playId = Guid.NewGuid().ToString();
        var request = new PresetScene.Request { PresetName = "features.policy-enterprise", Mangle = false };
        await _factory.PostSceneAsync(playId, nameof(PresetScene), request);
        var before = await CountOrganizationsAndUsersAsync();

        var response = await _factory.PostSceneRequestAsync(playId, nameof(PresetScene), request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(before, await CountOrganizationsAndUsersAsync());
    }

    private Task<(int Organizations, int Users)> CountOrganizationsAndUsersAsync() =>
        _factory.Data.ReadAsync(async db => (await db.Organizations.CountAsync(), await db.Users.CountAsync()));
}
