using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.Models.Data.Organizations.Policies;
using Bit.Seeder.Options;
using Bit.Seeder.Scenes;
using Bit.SeederApi.IntegrationTest.Fixtures.Hosts;
using Bit.Test.Common.Helpers;
using Microsoft.EntityFrameworkCore;
using Xunit;
using EfPolicy = Bit.Infrastructure.EntityFramework.AdminConsole.Models.Policy;

namespace Bit.SeederApi.IntegrationTest.Scenes;

public class OrganizationPolicySceneTests(InPlaySeederApiApplicationFactory factory)
    : IClassFixture<InPlaySeederApiApplicationFactory>
{
    private readonly string _playId = Guid.NewGuid().ToString();

    [Fact]
    public async Task SeedAsync_NewPolicies_CreatesRowsWithData()
    {
        var organizationId = (await factory.SeedOrganizationAsync(_playId)).OrganizationId;

        await SetAsync(organizationId, PolicyType.SingleOrg, enabled: true);
        await SetAsync(organizationId, PolicyType.ResetPassword, enabled: true, new() { ["autoEnrollEnabled"] = true });

        var policies = await GetPoliciesAsync(organizationId);
        Assert.Equal(2, policies.Count);
        Assert.All(policies, p => Assert.True(p.Enabled));
        Assert.Single(policies, p => p.Type == PolicyType.SingleOrg);
        var resetPassword = Assert.Single(policies, p => p.Type == PolicyType.ResetPassword);
        Assert.True(resetPassword.GetDataModel<ResetPasswordDataModel>().AutoEnrollEnabled);
    }

    [Fact]
    public async Task SeedAsync_ExistingPolicy_ReplacesEnabledAndData()
    {
        var organizationId = (await factory.SeedOrganizationAsync(_playId)).OrganizationId;
        await SetAsync(organizationId, PolicyType.MasterPassword, enabled: true, new() { ["minLength"] = 14 });
        var created = Assert.Single(await GetPoliciesAsync(organizationId));

        await SetAsync(organizationId, PolicyType.MasterPassword, enabled: false);

        var replaced = Assert.Single(await GetPoliciesAsync(organizationId));
        Assert.Equal(created.Id, replaced.Id);
        Assert.False(replaced.Enabled);
        Assert.Null(replaced.Data);
    }

    [Fact]
    public async Task SeedAsync_UsePoliciesOff_CreatesRow()
    {
        var organizationId =
            (await factory.SeedOrganizationAsync(_playId, new OrganizationOverrides { UsePolicies = false })).OrganizationId;

        await SetAsync(organizationId, PolicyType.SingleOrg, enabled: true);

        Assert.True(Assert.Single(await GetPoliciesAsync(organizationId)).Enabled);
    }

    private async Task SetAsync(
        Guid organizationId, PolicyType type, bool enabled, Dictionary<string, object>? policySettings = null)
    {
        var response = await factory.PostSceneRequestAsync(_playId, nameof(OrganizationPolicyScene),
            new OrganizationPolicyScene.Request
            {
                OrganizationId = organizationId,
                Type = type,
                Enabled = enabled,
                PolicySettings = policySettings
            });
        await Assert.SuccessResponseAsync(response);
    }

    private Task<List<EfPolicy>> GetPoliciesAsync(Guid organizationId) =>
        factory.Data.ReadAsync(db => db.Policies.Where(p => p.OrganizationId == organizationId).ToListAsync());
}
