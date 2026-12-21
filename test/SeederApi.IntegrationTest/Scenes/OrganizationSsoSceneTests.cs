using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.Models.Data.Organizations.Policies;
using Bit.Core.Auth.Enums;
using Bit.Core.Billing.Enums;
using Bit.Seeder.Options;
using Bit.Seeder.Scenes;
using Bit.SeederApi.IntegrationTest.Fixtures.Hosts;
using Bit.Test.Common.Helpers;
using Microsoft.EntityFrameworkCore;
using Xunit;
using EfPolicy = Bit.Infrastructure.EntityFramework.AdminConsole.Models.Policy;

namespace Bit.SeederApi.IntegrationTest.Scenes;

public class OrganizationSsoSceneTests : IClassFixture<InPlaySeederApiApplicationFactory>, IAsyncLifetime
{
    private const string _authority = "https://idp.example/oauth2/default";
    private const string _clientId = "seeder-client-id";
    private const string _clientSecret = "fake-test-client-secret";

    private readonly HttpClient _client;
    private readonly InPlaySeederApiApplicationFactory _factory;
    private readonly string _playId = Guid.NewGuid().ToString();

    public OrganizationSsoSceneTests(InPlaySeederApiApplicationFactory factory)
    {
        _factory = factory;
        _client = _factory.CreateAuthenticatedClient();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        var deleteResponse = await _client.DeleteAsync($"/seed/{_playId}");
        await Assert.SuccessResponseAsync(deleteResponse);
        _client.Dispose();
    }

    [Fact]
    public async Task SeedAsync_TrustedDeviceEncryption_UpsertsExistingPolicies()
    {
        var organizationId = await SeedOrganizationWithoutSsoAsync();
        var existingResetPassword = new Policy
        {
            OrganizationId = organizationId,
            Type = PolicyType.ResetPassword,
            Enabled = false,
        };
        existingResetPassword.SetDataModel(new ResetPasswordDataModel { AutoEnrollEnabled = false });
        await _factory.AddPolicyAsync(new Policy
        {
            OrganizationId = organizationId,
            Type = PolicyType.SingleOrg,
            Enabled = false,
        });
        await _factory.AddPolicyAsync(existingResetPassword);
        var request = Sso(organizationId, "tde-upsert");
        request.MemberDecryptionType = MemberDecryptionType.TrustedDeviceEncryption;

        await _factory.PostSceneAsync(_playId, nameof(OrganizationSsoScene), request);

        var policies = await GetPoliciesAsync(organizationId);
        Assert.Equal(3, policies.Count);
        Assert.All(policies, p => Assert.True(p.Enabled));
        var resetPassword = policies.Single(p => p.Type == PolicyType.ResetPassword);
        Assert.Equal(existingResetPassword.Id, resetPassword.Id);
        Assert.True(resetPassword.GetDataModel<ResetPasswordDataModel>().AutoEnrollEnabled);
        Assert.Single(policies, p => p.Type == PolicyType.RequireSso);
    }

    [Fact]
    public async Task SeedAsync_MasterPasswordWithRequireSsoLoginPolicy_AddsSingleOrgAndRequireSso()
    {
        var organizationId = await SeedOrganizationWithoutSsoAsync();
        var request = Sso(organizationId, "mp-policies");
        request.RequireSsoLoginPolicy = true;

        await _factory.PostSceneAsync(_playId, nameof(OrganizationSsoScene), request);

        var policies = await GetPoliciesAsync(organizationId);
        Assert.Equal(2, policies.Count);
        Assert.All(policies, p => Assert.True(p.Enabled));
        Assert.Single(policies, p => p.Type == PolicyType.SingleOrg);
        Assert.Single(policies, p => p.Type == PolicyType.RequireSso);
    }

    private async Task<Guid> SeedOrganizationWithoutSsoAsync()
    {
        var owner = await _factory.SeedUserAsync(_playId);
        var result = await _factory.PostSceneAsync(_playId, nameof(SingleOrganizationScene), new SingleOrganizationScene.Request
        {
            OwnerUserId = owner.UserId,
            PlanType = PlanType.EnterpriseAnnually,
            Name = "SSO Org",
            Domain = $"sso-{Guid.NewGuid():N}.example.com",
            Seats = 10,
            Overrides = new OrganizationOverrides { UseSso = false }
        });

        return result.GetProperty("organizationId").GetGuid();
    }

    private static OrganizationSsoScene.Request Sso(Guid organizationId, string identifier) => new()
    {
        OrganizationId = organizationId,
        Identifier = identifier,
        Authority = _authority,
        ClientId = _clientId,
        ClientSecret = _clientSecret,
    };

    private Task<List<EfPolicy>> GetPoliciesAsync(Guid organizationId) =>
        _factory.Data.ReadAsync(db => db.Policies.Where(p => p.OrganizationId == organizationId).ToListAsync());
}
