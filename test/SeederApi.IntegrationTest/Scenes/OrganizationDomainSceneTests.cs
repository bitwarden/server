using System.Net;
using Bit.Core.Billing.Enums;
using Bit.Core.Enums;
using Bit.Core.Repositories;
using Bit.Seeder.Options;
using Bit.Seeder.Scenes;
using Duende.IdentityModel.Client;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Scenes;

public class OrganizationDomainSceneTests : IClassFixture<InPlaySeederApiApplicationFactory>, IAsyncLifetime
{
    private readonly HttpClient _client;
    private readonly InPlaySeederApiApplicationFactory _factory;
    private readonly string _playId = Guid.NewGuid().ToString();

    public OrganizationDomainSceneTests(InPlaySeederApiApplicationFactory factory)
    {
        _factory = factory;
        _client = _factory.CreateClient();
        _client.SetBasicAuthentication(_factory.Username, _factory.Password);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        var deleteResponse = await _client.DeleteAsync($"/seed/{_playId}");
        deleteResponse.EnsureSuccessStatusCode();
        _client.Dispose();
    }

    [Fact]
    public async Task SeedAsync_UnknownOrganization_ReturnsBadRequestAndWritesNoDomain()
    {
        var unknownOrganizationId = Guid.NewGuid();

        var response = await PostDomainAsync(unknownOrganizationId, UniqueDomain());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await CountDomainsAsync(unknownOrganizationId));
    }

    [Theory]
    [InlineData("not a domain")]
    [InlineData("https://claimed.example")]
    [InlineData("www.claimed.example")]
    [InlineData("claimed")]
    [InlineData("<script>.example")]
    public async Task SeedAsync_InvalidDomainName_ReturnsBadRequestAndWritesNoDomain(string domainName)
    {
        var organization = await _client.SeedOrganizationAsync(_playId);

        var response = await PostDomainAsync(organization.OrganizationId, domainName);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await CountDomainsAsync(organization.OrganizationId));
    }

    [Fact]
    public async Task SeedAsync_OrganizationWithoutUseOrganizationDomains_ReturnsBadRequestAndWritesNoDomain()
    {
        var organization = await SeedOrganizationAsync(new OrganizationOverrides { UseOrganizationDomains = false });

        var response = await PostDomainAsync(organization.OrganizationId, UniqueDomain());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await CountDomainsAsync(organization.OrganizationId));
    }

    [Fact]
    public async Task SeedAsync_DomainVerifiedByAnotherOrganization_ReturnsBadRequestAndWritesNoDomain()
    {
        var domainName = UniqueDomain();
        var first = await _client.SeedOrganizationAsync(_playId);
        var second = await _client.SeedOrganizationAsync(_playId);
        await _client.PostSceneAsync(_playId, nameof(OrganizationDomainScene), new OrganizationDomainScene.Request
        {
            OrganizationId = first.OrganizationId,
            DomainName = domainName
        });

        var response = await PostDomainAsync(second.OrganizationId, domainName.ToUpperInvariant());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await CountDomainsAsync(second.OrganizationId));
    }

    [Fact]
    public async Task SeedAsync_SameDomainTwiceOnOneOrganization_ReturnsBadRequestAndKeepsOneDomain()
    {
        var domainName = UniqueDomain();
        var organization = await _client.SeedOrganizationAsync(_playId);
        await _client.PostSceneAsync(_playId, nameof(OrganizationDomainScene), new OrganizationDomainScene.Request
        {
            OrganizationId = organization.OrganizationId,
            DomainName = domainName
        });

        var response = await PostDomainAsync(organization.OrganizationId, domainName);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(1, await CountDomainsAsync(organization.OrganizationId));
    }

    [Fact]
    public async Task SeedAsync_ValidDomain_StoresLowercasedVerifiedDomain()
    {
        var domainName = UniqueDomain();
        var organization = await _client.SeedOrganizationAsync(_playId);

        var result = await _client.PostSceneAsync(_playId, nameof(OrganizationDomainScene), new OrganizationDomainScene.Request
        {
            OrganizationId = organization.OrganizationId,
            DomainName = domainName.ToUpperInvariant()
        });

        Assert.Equal(domainName, result.GetProperty("domainName").GetString());
        var domainId = result.GetProperty("organizationDomainId").GetGuid();
        var stored = await _factory.QueryAsync(db => db.OrganizationDomains.SingleAsync(od => od.Id == domainId));
        Assert.Equal(organization.OrganizationId, stored.OrganizationId);
        Assert.Equal(domainName, stored.DomainName);
        Assert.NotNull(stored.VerifiedDate);
        Assert.NotNull(stored.LastCheckedDate);
        Assert.StartsWith("bw=", stored.Txt);
        Assert.Equal(47, stored.Txt.Length);
    }

    [Fact]
    public async Task SeedAsync_ConfirmedMemberOnDomain_IsClaimedAndOffDomainMemberIsNot()
    {
        var domainName = UniqueDomain();
        var organization = await _client.SeedOrganizationAsync(_playId);
        await _client.PostSceneAsync(_playId, nameof(OrganizationDomainScene), new OrganizationDomainScene.Request
        {
            OrganizationId = organization.OrganizationId,
            DomainName = domainName
        });

        var claimedMemberId = await SeedNoMasterPasswordMemberAsync(organization, $"member-{Guid.NewGuid():N}@{domainName}");
        var offDomainMemberId = await SeedNoMasterPasswordMemberAsync(organization, $"member-{Guid.NewGuid():N}@{UniqueDomain()}");

        var claimed = await _factory.ExecuteQueryAsync<IOrganizationUserRepository, ICollection<Core.Entities.OrganizationUser>>(
            repository => repository.GetManyByOrganizationWithClaimedDomainsAsync(organization.OrganizationId));

        var claimedIds = claimed.Select(ou => ou.Id).ToHashSet();
        Assert.Contains(claimedMemberId, claimedIds);
        Assert.DoesNotContain(offDomainMemberId, claimedIds);
    }

    private async Task<Guid> SeedNoMasterPasswordMemberAsync(SeededOrganization organization, string email)
    {
        var user = await _client.PostSceneAsync(_playId, nameof(SingleUserNoMasterPasswordScene), new SingleUserNoMasterPasswordScene.Request
        {
            Email = email,
            EmailVerified = true
        });

        var member = await _client.PostSceneAsync(_playId, nameof(OrganizationUserScene), new OrganizationUserScene.Request
        {
            UserId = user.GetProperty("userId").GetGuid(),
            OrganizationId = organization.OrganizationId,
            OrganizationKeyB64 = organization.OrganizationKeyB64,
            OrganizationUserType = OrganizationUserType.User,
            OrganizationUserStatusType = OrganizationUserStatusType.Confirmed
        });

        return member.GetProperty("organizationUserId").GetGuid();
    }

    private async Task<SeededOrganization> SeedOrganizationAsync(OrganizationOverrides overrides)
    {
        var owner = await _client.SeedUserAsync(_playId);
        var result = await _client.PostSceneAsync(_playId, nameof(SingleOrganizationScene), new SingleOrganizationScene.Request
        {
            OwnerUserId = owner.UserId,
            PlanType = PlanType.EnterpriseAnnually,
            Name = "Domain Org",
            Domain = UniqueDomain(),
            Seats = 10,
            Overrides = overrides
        });

        return new SeededOrganization(
            result.GetProperty("organizationId").GetGuid(),
            result.GetProperty("organizationUserId").GetGuid(),
            result.GetProperty("organizationKeyB64").GetString()!,
            owner);
    }

    private Task<HttpResponseMessage> PostDomainAsync(Guid organizationId, string domainName) =>
        _client.PostSceneRequestAsync(_playId, nameof(OrganizationDomainScene), new OrganizationDomainScene.Request
        {
            OrganizationId = organizationId,
            DomainName = domainName
        });

    private Task<int> CountDomainsAsync(Guid organizationId) =>
        _factory.QueryAsync(db => db.OrganizationDomains.CountAsync(od => od.OrganizationId == organizationId));

    private static string UniqueDomain() => $"claimed-{Guid.NewGuid():N}.example";
}
