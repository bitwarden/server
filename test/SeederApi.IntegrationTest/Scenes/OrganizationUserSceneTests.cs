using Bit.Core.Enums;
using Bit.Seeder.Scenes;
using Bit.SeederApi.IntegrationTest.Fixtures.Hosts;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Scenes;

/// <summary>
/// Exercises OrganizationUserScene through POST /seed: a Staged member is recorded by email (no
/// <c>UserId</c> or <c>Key</c>), so the invite link accept flow can find it by email.
/// </summary>
public class OrganizationUserSceneTests : IClassFixture<InPlaySeederApiApplicationFactory>
{
    private readonly InPlaySeederApiApplicationFactory _factory;

    public OrganizationUserSceneTests(InPlaySeederApiApplicationFactory factory)
    {
        _factory = factory;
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
        var memberEmail = await _factory.Data.ReadAsync(db =>
            db.Users.Where(u => u.Id == member.UserId).Select(u => u.Email).SingleAsync());
        var organizationUser = await _factory.Data.ReadAsync(db =>
            db.OrganizationUsers.SingleAsync(ou => ou.Id == organizationUserId));

        Assert.Equal(organization.OrganizationId, organizationUser.OrganizationId);
        Assert.Equal(OrganizationUserStatusType.Staged, organizationUser.Status);
        Assert.Equal(OrganizationUserType.User, organizationUser.Type);
        Assert.Null(organizationUser.UserId);
        Assert.Equal(memberEmail, organizationUser.Email);
        Assert.Null(organizationUser.Key);
        Assert.Null(organizationUser.ResetPasswordKey);
    }
}
