using Bit.Seeder.Scenes;
using Bit.SeederApi.IntegrationTest.Fixtures.Hosts;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Scenes;

public class OrganizationAccessRuleSceneTests : IClassFixture<InPlaySeederApiApplicationFactory>
{
    private readonly InPlaySeederApiApplicationFactory _factory;

    public OrganizationAccessRuleSceneTests(InPlaySeederApiApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task SeedAsync_SameOrganizationCollection_GovernsCollection()
    {
        var playId = Guid.NewGuid().ToString();
        var org = await _factory.SeedOrganizationAsync(playId);
        var collectionResult = await _factory.PostSceneAsync(playId, nameof(OrganizationCollectionScene),
            new OrganizationCollectionScene.Request
            {
                OrganizationId = org.OrganizationId,
                OrganizationKeyB64 = org.OrganizationKeyB64,
                Name = "Collection"
            });
        var collectionId = collectionResult.GetProperty("collectionId").GetGuid();
        var request = Rule(org.OrganizationId, "Office");
        request.CollectionIds = [collectionId];

        var result = await _factory.PostSceneAsync(playId, nameof(OrganizationAccessRuleScene), request);

        var accessRuleId = result.GetProperty("accessRuleId").GetGuid();
        Assert.True(await _factory.Data.ReadAsync(db =>
            db.AccessRules.AnyAsync(r => r.Id == accessRuleId && r.OrganizationId == org.OrganizationId)));
        Assert.True(await _factory.Data.ReadAsync(db =>
            db.Collections.AnyAsync(c => c.Id == collectionId && c.AccessRuleId == accessRuleId)));
    }

    private static OrganizationAccessRuleScene.Request Rule(Guid organizationId, string name) =>
        new() { OrganizationId = organizationId, Name = name };
}
