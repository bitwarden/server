using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Bit.Api.IntegrationTest.Factories;
using Bit.Api.IntegrationTest.Helpers;
using Bit.Core;
using Bit.Core.AdminConsole.AbilitiesCache;
using Bit.Core.Entities;
using Bit.Core.Models.Data;
using Bit.Core.Repositories;
using Bit.Core.Vault.Entities;
using Bit.Core.Vault.Enums;
using Bit.Core.Vault.Repositories;
using NSubstitute;
using Xunit;

namespace Bit.Services.Pam.IntegrationTest;

/// <summary>
/// The release and refusal of a gated item's secrets (PAM-668): a single read a lease or the Owner/Admin exemption
/// releases, and an attachment download or mutation refused for want of a lease.
/// </summary>
public class CredentialAccessAuditTests(ApiApplicationFactory factory)
    : AccessRuleIntegrationTestBase(factory, "pam-credential-access-audit")
{
    private Collection _gating = null!;
    private Cipher _cipher = null!;
    private Guid _ownerId;

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        FeatureService.IsEnabled(FeatureFlagKeys.PamDisableSqlAuditLogging).Returns(false);
        await SetAdminExemptionAsync(false);

        _ownerId = (await Factory.GetService<IUserRepository>().GetByEmailAsync(OwnerEmail))!.Id;
        var organizationUserRepository = Factory.GetService<IOrganizationUserRepository>();
        var ownerMembership = (await organizationUserRepository.GetByOrganizationAsync(Organization.Id, _ownerId))!;
        // A lease releases only to a licensed holder; the claim is read at login.
        ownerMembership.AccessPam = true;
        await organizationUserRepository.ReplaceAsync(ownerMembership);

        _gating = await OrganizationTestHelpers.CreateCollectionAsync(Factory, Organization.Id, "Gated",
            users: [new CollectionAccessSelection { Id = ownerMembership.Id, Manage = true }]);
        _cipher = new Cipher { Type = CipherType.Login, OrganizationId = Organization.Id, Data = "{}" };
        await Factory.GetService<ICipherRepository>().CreateAsync(_cipher, [_gating.Id]);

        await LoginHelper.LoginAsync(OwnerEmail);
        // No human_approval condition, so a request approves automatically.
        var rule = await Client.PostAsJsonAsync(AccessRulesUrl, new
        {
            name = "Production database",
            enabled = true,
            conditions = new JsonArray(),
            collections = new[] { _gating.Id },
        });
        rule.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task ReadingALeasedItem_RecordsEachRelease()
    {
        var leaseId = await LeaseAsync();

        (await Client.GetAsync($"ciphers/{_cipher.Id}")).EnsureSuccessStatusCode();
        (await Client.GetAsync($"ciphers/{_cipher.Id}/details")).EnsureSuccessStatusCode();

        var rows = await GetTrailAsync("credentialAccessed");
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row =>
        {
            Assert.Equal(_cipher.Id, row!["cipherId"]!.GetValue<Guid>());
            Assert.Equal(_gating.Id, row["collectionId"]!.GetValue<Guid>());
            Assert.Equal(leaseId, row["leaseId"]!.GetValue<Guid>());
            Assert.Equal(_ownerId, row["actorId"]!.GetValue<Guid>());
            Assert.False(row["incomplete"]!.GetValue<bool>());
        });
    }

    [Fact]
    public async Task ReadingAGatedItemWithoutALease_RecordsNothing()
    {
        var response = await Client.GetAsync($"ciphers/{_cipher.Id}");
        response.EnsureSuccessStatusCode();

        Assert.Empty(await GetTrailAsync("credentialAccessed"));
        Assert.Empty(await GetTrailAsync("credentialAccessDenied"));
    }

    [Fact]
    public async Task DownloadingAGatedAttachmentWithoutALease_RecordsTheRefusal()
    {
        var response = await Client.GetAsync($"ciphers/{_cipher.Id}/attachment/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var row = Assert.Single(await GetTrailAsync("credentialAccessDenied"))!;
        Assert.Equal(_cipher.Id, row["cipherId"]!.GetValue<Guid>());
        Assert.Equal(_gating.Id, row["collectionId"]!.GetValue<Guid>());
        Assert.Equal(_ownerId, row["actorId"]!.GetValue<Guid>());
    }

    [Fact]
    public async Task DeletingAGatedItemWithoutALease_RecordsTheRefusal()
    {
        var response = await Client.DeleteAsync($"ciphers/{_cipher.Id}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var row = Assert.Single(await GetTrailAsync("credentialAccessDenied"))!;
        Assert.Equal(_cipher.Id, row["cipherId"]!.GetValue<Guid>());
        Assert.Empty(await GetTrailAsync("credentialAccessed"));
    }

    [Fact]
    public async Task AnAdminReadUnderTheExemption_RecordsTheReleaseWithNoLease()
    {
        await SetAdminExemptionAsync(true);

        var response = await Client.GetAsync($"ciphers/{_cipher.Id}/admin");
        response.EnsureSuccessStatusCode();

        var row = Assert.Single(await GetTrailAsync("credentialAccessed"))!;
        Assert.Equal(_cipher.Id, row["cipherId"]!.GetValue<Guid>());
        Assert.Equal(_gating.Id, row["collectionId"]!.GetValue<Guid>());
        Assert.True(row["leaseId"] == null || row["leaseId"]!.GetValue<Guid?>() == null);
    }

    /// <summary>Submits and activates a request for the cipher, returning the lease's id.</summary>
    private async Task<Guid> LeaseAsync()
    {
        var submit = await Client.PostAsJsonAsync($"leases/ciphers/{_cipher.Id}", new { durationSeconds = 3600 });
        submit.EnsureSuccessStatusCode();
        var requestId = (await submit.Content.ReadFromJsonAsync<JsonObject>())!["request"]!["id"]!.GetValue<Guid>();

        var activate = await Client.PostAsync($"access-requests/{requestId}/activate", null);
        activate.EnsureSuccessStatusCode();
        return (await activate.Content.ReadFromJsonAsync<JsonObject>())!["id"]!.GetValue<Guid>();
    }

    /// <summary>
    /// Rules gate only in an organization with Privileged Controls. With the exemption, an Owner reads every gated
    /// item on the "/admin" endpoints without a lease.
    /// </summary>
    private async Task SetAdminExemptionAsync(bool exempt)
    {
        Organization.UsePam = true;
        Organization.AllowAdminAccessToAllCollectionItems = exempt;
        await Factory.GetService<IOrganizationRepository>().UpsertAsync(Organization);
        await Factory.GetService<IOrganizationAbilityCacheService>()
            .UpsertOrganizationAbilityAsync(Organization, CancellationToken.None);
    }

    private async Task<JsonArray> GetTrailAsync(string kind)
    {
        var response = await Client.GetAsync($"organizations/{Organization.Id}/audit?kind={kind}");
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonObject>())!["data"]!.AsArray();
    }
}
