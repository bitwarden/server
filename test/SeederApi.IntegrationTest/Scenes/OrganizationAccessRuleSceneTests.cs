using System.Net;
using Bit.Seeder.Scenes;
using Bit.SeederApi.IntegrationTest.ApplicationFactories;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Scenes;

public class OrganizationAccessRuleSceneTests : IClassFixture<InPlaySeederApiApplicationFactory>, IAsyncLifetime
{
    private readonly HttpClient _client;
    private readonly InPlaySeederApiApplicationFactory _factory;

    public OrganizationAccessRuleSceneTests(InPlaySeederApiApplicationFactory factory)
    {
        _factory = factory;
        _client = _factory.CreateAuthenticatedClient();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _client.DeleteAsync("/seed");
        _client.Dispose();
    }

    [Fact]
    public async Task SeedAsync_InvalidCidr_ReturnsBadRequestWithoutWrites()
    {
        var playId = Guid.NewGuid().ToString();
        var org = await _factory.SeedOrganizationAsync(playId);
        var request = Rule(org.OrganizationId, "Office");
        request.IpAllowlistCidrs = ["10.0.0.0/33"];

        var response = await _factory.PostSceneRequestAsync(playId, nameof(OrganizationAccessRuleScene), request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Invalid CIDR", await response.Content.ReadAsStringAsync());
        Assert.Equal(0, await CountRulesAsync(org.OrganizationId));
    }

    [Fact]
    public async Task SeedAsync_EmptyIpAllowlist_ReturnsBadRequestWithoutWrites()
    {
        var playId = Guid.NewGuid().ToString();
        var org = await _factory.SeedOrganizationAsync(playId);
        var request = Rule(org.OrganizationId, "Office");
        request.IpAllowlistCidrs = [];

        var response = await _factory.PostSceneRequestAsync(playId, nameof(OrganizationAccessRuleScene), request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("at least one CIDR", await response.Content.ReadAsStringAsync());
        Assert.Equal(0, await CountRulesAsync(org.OrganizationId));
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
        Assert.True(await _factory.AccessRuleExistsAsync(accessRuleId, org.OrganizationId));
        Assert.True(await _factory.CollectionIsGovernedByAccessRuleAsync(collectionId, accessRuleId));
    }

    private static OrganizationAccessRuleScene.Request Rule(Guid organizationId, string name) =>
        new() { OrganizationId = organizationId, Name = name };

    private Task<int> CountRulesAsync(Guid organizationId) =>
        _factory.CountAccessRulesAsync(organizationId);
}
