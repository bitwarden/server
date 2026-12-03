using System.Net;
using Bit.Core.Enums;
using Bit.Seeder.Scenes;
using Bit.SeederApi.IntegrationTest.ApplicationFactories;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Scenes;

/// <summary>
/// Exercises OrganizationUserScene through POST /seed: a Staged member is recorded by email only (no
/// <c>UserId</c>, <c>Key</c> or <c>ExternalId</c>), so the invite link accept flow can find it by email.
/// </summary>
public class OrganizationUserSceneTests : IClassFixture<InPlaySeederApiApplicationFactory>, IAsyncLifetime
{
    private readonly HttpClient _client;
    private readonly InPlaySeederApiApplicationFactory _factory;

    public OrganizationUserSceneTests(InPlaySeederApiApplicationFactory factory)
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
    public async Task OrganizationUserScene_Staged_RecordsMemberByEmailWithoutUserOrKey()
    {
        var playId = Guid.NewGuid().ToString();
        var organization = await _factory.SeedOrganizationAsync(playId);
        var member = await _factory.SeedUserAsync(playId);

        var result = await _factory.PostSceneAsync(playId, nameof(OrganizationUserScene), new OrganizationUserScene.Request
        {
            UserId = member.UserId,
            OrganizationId = organization.OrganizationId,
            OrganizationKeyB64 = organization.OrganizationKeyB64,
            OrganizationUserType = OrganizationUserType.User,
            OrganizationUserStatusType = OrganizationUserStatusType.Staged
        });

        var organizationUserId = result.GetProperty("organizationUserId").GetGuid();
        var memberEmail = await _factory.GetUserEmailAsync(member.UserId);
        var organizationUser = await _factory.GetOrganizationUserAsync(organizationUserId);

        Assert.Equal(organization.OrganizationId, organizationUser.OrganizationId);
        Assert.Equal(OrganizationUserStatusType.Staged, organizationUser.Status);
        Assert.Equal(OrganizationUserType.User, organizationUser.Type);
        Assert.Null(organizationUser.UserId);
        Assert.Equal(memberEmail, organizationUser.Email);
        Assert.Null(organizationUser.Key);
        Assert.Null(organizationUser.ResetPasswordKey);
    }

    [Fact]
    public async Task OrganizationUserScene_StagedWithAccountRecovery_ReturnsBadRequestWithoutWrites()
    {
        var playId = Guid.NewGuid().ToString();
        var organization = await _factory.SeedOrganizationAsync(playId);
        var member = await _factory.SeedUserAsync(playId);
        var memberEmail = await _factory.GetUserEmailAsync(member.UserId);

        var response = await _factory.PostSceneRequestAsync(playId, nameof(OrganizationUserScene), new OrganizationUserScene.Request
        {
            UserId = member.UserId,
            OrganizationId = organization.OrganizationId,
            OrganizationKeyB64 = organization.OrganizationKeyB64,
            OrganizationUserType = OrganizationUserType.User,
            OrganizationUserStatusType = OrganizationUserStatusType.Staged,
            UserKeyB64 = member.UserKeyB64
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(await _factory.OrganizationUserExistsForUserOrEmailAsync(
            organization.OrganizationId, member.UserId, memberEmail));
    }
}
