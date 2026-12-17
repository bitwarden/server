using System.Net;
using Bit.Seeder.Scenes;
using Bit.SeederApi.IntegrationTest.Fixtures;
using Bit.SeederApi.IntegrationTest.Fixtures.Hosts;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Scenes;

public class OrganizationInviteLinkSceneTests : IClassFixture<InPlaySeederApiApplicationFactory>
{
    private readonly InPlaySeederApiApplicationFactory _factory;
    private readonly string _playId = Guid.NewGuid().ToString();

    public OrganizationInviteLinkSceneTests(InPlaySeederApiApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task SeedAsync_EnterpriseOrganization_CreatesLinkAndReturnsWorkingUrl()
    {
        var organization = await _factory.SeedOrganizationAsync(_playId);

        var result = await _factory.PostSceneAsync(_playId, nameof(OrganizationInviteLinkScene),
            InviteLink(organization, " Example.com ", "", "acme.example"));

        var code = result.GetProperty("code").GetString()!;
        var fragment = result.GetProperty("inviteUrlFragment").GetString()!;
        var url = result.GetProperty("inviteUrl").GetString()!;

        var link = await _factory.Data.GetOrganizationInviteLinkAsync(organization.OrganizationId);
        Assert.NotNull(link);
        Assert.Equal(result.GetProperty("inviteLinkId").GetGuid(), link.Id);
        Assert.Equal(code, link.Code);
        Assert.Equal(["example.com", "acme.example"], link.GetAllowedDomains());
        Assert.False(link.SupportsConfirmation);

        var prefix = $"#/join/{organization.OrganizationId}/{code}?key=";
        Assert.StartsWith(prefix, fragment);
        var secret = fragment[prefix.Length..];
        Assert.Matches("^[A-Za-z0-9_=-]+$", secret);
        Assert.EndsWith("/" + fragment, url);

        // The secret only lives in the URL; the stored sealed invite must not contain it.
        Assert.False(string.IsNullOrEmpty(link.Invite));
        Assert.DoesNotContain(secret, link.Invite);
    }

    [Fact]
    public async Task SeedAsync_WrongOrganizationKey_ReturnsBadRequestAndCreatesNoLink()
    {
        var organization = await _factory.SeedOrganizationAsync(_playId);
        var otherOrganization = await _factory.SeedOrganizationAsync(_playId);

        var response = await _factory.PostSceneRequestAsync(_playId, nameof(OrganizationInviteLinkScene),
            new OrganizationInviteLinkScene.Request
            {
                OrganizationId = organization.OrganizationId,
                OrganizationKeyB64 = otherOrganization.OrganizationKeyB64,
                AllowedDomains = ["example.com"]
            });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(await _factory.Data.ReadAsync(db =>
            db.OrganizationInviteLinks.AnyAsync(l => l.OrganizationId == organization.OrganizationId)));
    }

    private static OrganizationInviteLinkScene.Request InviteLink(
        SeededOrganization organization, params string[] allowedDomains) => new()
        {
            OrganizationId = organization.OrganizationId,
            OrganizationKeyB64 = organization.OrganizationKeyB64,
            AllowedDomains = [.. allowedDomains]
        };
}
