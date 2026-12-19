using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Bit.Api.IntegrationTest.Factories;
using Bit.Api.IntegrationTest.Helpers;
using Bit.Core;
using Bit.Core.AdminConsole.AbilitiesCache;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Models.Data;
using Bit.Core.Repositories;
using Bit.Core.Vault.Entities;
using Bit.Core.Vault.Enums;
using Bit.Core.Vault.Repositories;
using NSubstitute;
using Xunit;

namespace Bit.Services.Pam.IntegrationTest;

/// <summary>
/// The governance dashboard routes over the real request pipeline (the Api host over in-memory SQLite): who may read
/// them, when they are withdrawn, and the shape of what comes back from real rows.
/// </summary>
public class GovernanceEndpointsTests(ApiApplicationFactory factory)
    : AccessRuleIntegrationTestBase(factory, "pam-governance")
{
    private string GovernanceUrl => $"organizations/{Organization.Id}/pam/governance";

    public static TheoryData<string> Routes => new()
    {
        "gating-gaps",
    };

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        FeatureService.IsEnabled(FeatureFlagKeys.PamGovernance).Returns(true);
        FeatureService.IsEnabled(FeatureFlagKeys.PamAccessConnector).Returns(true);
        FeatureService.IsEnabled(FeatureFlagKeys.PamDisableSqlAuditLogging).Returns(false);
        await SetUsePamAsync(Organization, true);
        await LoginHelper.LoginAsync(OwnerEmail);
    }

    private async Task SetUsePamAsync(Core.AdminConsole.Entities.Organization organization, bool usePam)
    {
        organization.UsePam = usePam;
        await Factory.GetService<IOrganizationRepository>().ReplaceAsync(organization);
        await Factory.GetService<IOrganizationAbilityCacheService>().UpsertOrganizationAbilityAsync(organization);
    }

    private async Task<JsonObject> GetJsonAsync(string path)
    {
        var response = await Client.GetAsync($"{GovernanceUrl}/{path}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonObject>())!;
    }

    private async Task<Collection> CreateCollectionAsync()
    {
        var collection = new Collection { OrganizationId = Organization.Id, Name = "2.encrypted-name" };
        collection.SetNewId();
        await Factory.GetService<ICollectionRepository>().CreateAsync(collection, null, null);
        return collection;
    }

    private async Task<Cipher> CreateCipherAsync(params Guid[] collectionIds)
    {
        var cipher = new Cipher { Type = CipherType.Login, OrganizationId = Organization.Id, Data = "{}" };
        cipher.SetNewId();
        await Factory.GetService<ICipherRepository>().CreateAsync(cipher, collectionIds);
        return cipher;
    }

    private async Task<Guid> CreateRuleAsync(bool enabled, params Guid[] collectionIds)
    {
        var response = await Client.PostAsJsonAsync($"organizations/{Organization.Id}/access-rules", new
        {
            name = $"Production database {Guid.NewGuid()}",
            enabled,
            conditions = JsonNode.Parse("""[{"kind":"human_approval","approverCount":1}]"""),
            collections = collectionIds,
        });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<JsonObject>())!["id"]!.GetValue<Guid>();
    }

    // Authorization ---------------------------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Read_AsOwner_IsOk(string route)
    {
        var response = await Client.GetAsync($"{GovernanceUrl}/{route}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Read_AsAdmin_IsOk(string route)
    {
        var (email, _) = await OrganizationTestHelpers.CreateNewUserWithAccountAsync(
            Factory, Organization.Id, OrganizationUserType.Admin);
        await LoginHelper.LoginAsync(email);

        var response = await Client.GetAsync($"{GovernanceUrl}/{route}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Read_AsCustomUserWithAccessReportsOnly_IsOk(string route)
    {
        // No collection access, no ManageAccessRules, no AccessEventLogs: the figures are organization-wide.
        var (email, _) = await OrganizationTestHelpers.CreateNewUserWithAccountAsync(Factory, Organization.Id,
            OrganizationUserType.Custom, new Permissions { AccessReports = true });
        await LoginHelper.LoginAsync(email);

        var response = await Client.GetAsync($"{GovernanceUrl}/{route}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Read_AsPlainUser_IsForbidden(string route)
    {
        var (email, _) = await OrganizationTestHelpers.CreateNewUserWithAccountAsync(
            Factory, Organization.Id, OrganizationUserType.User);
        await LoginHelper.LoginAsync(email);

        var response = await Client.GetAsync($"{GovernanceUrl}/{route}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Read_AsCustomUserWithoutAccessReports_IsForbidden(string route)
    {
        var (email, _) = await OrganizationTestHelpers.CreateNewUserWithAccountAsync(Factory, Organization.Id,
            OrganizationUserType.Custom,
            new Permissions { AccessReports = false, ManageAccessRules = true, AccessEventLogs = true, EditAnyCollection = true });
        await LoginHelper.LoginAsync(email);

        var response = await Client.GetAsync($"{GovernanceUrl}/{route}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Read_AsNonMember_IsForbidden(string route)
    {
        var outsiderEmail = $"outsider-{Guid.NewGuid()}@bitwarden.com";
        await Factory.LoginWithNewAccount(outsiderEmail);
        await LoginHelper.LoginAsync(outsiderEmail);

        var response = await Client.GetAsync($"{GovernanceUrl}/{route}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Read_AsOwnerOfAnotherOrganization_IsForbidden(string route)
    {
        var otherOwnerEmail = $"other-owner-{Guid.NewGuid()}@bitwarden.com";
        await Factory.LoginWithNewAccount(otherOwnerEmail);
        var (otherOrganization, _) = await OrganizationTestHelpers.SignUpAsync(Factory, plan: Bit.Core.Billing.Enums.PlanType.EnterpriseAnnually,
            ownerEmail: otherOwnerEmail, passwordManagerSeats: 10, paymentMethod: Bit.Core.Enums.PaymentMethodType.Card);
        await SetUsePamAsync(otherOrganization, true);
        await LoginHelper.LoginAsync(otherOwnerEmail);

        var response = await Client.GetAsync($"{GovernanceUrl}/{route}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Read_AsProviderUserForTheOrganization_IsForbidden(string route)
    {
        await LoginAsProviderForOrganizationAsync();

        var response = await Client.GetAsync($"{GovernanceUrl}/{route}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Read_WhenTheOrganizationLacksPam_IsNotFound(string route)
    {
        await SetUsePamAsync(Organization, false);

        var response = await Client.GetAsync($"{GovernanceUrl}/{route}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Read_WhenTheOrganizationIsDisabled_IsNotFound(string route)
    {
        Organization.Enabled = false;
        await Factory.GetService<IOrganizationRepository>().ReplaceAsync(Organization);
        await Factory.GetService<IOrganizationAbilityCacheService>().UpsertOrganizationAbilityAsync(Organization);

        var response = await Client.GetAsync($"{GovernanceUrl}/{route}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Read_WithTheGovernanceFlagOff_IsNotFound(string route)
    {
        FeatureService.IsEnabled(FeatureFlagKeys.PamGovernance).Returns(false);

        var response = await Client.GetAsync($"{GovernanceUrl}/{route}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Read_WithThePamFlagOff_IsNotFound(string route)
    {
        FeatureService.IsEnabled(FeatureFlagKeys.Pam).Returns(false);

        var response = await Client.GetAsync($"{GovernanceUrl}/{route}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // Validation ------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("gating-gaps?continuationToken=nonsense")]
    public async Task Read_InvalidQuery_IsBadRequest(string pathAndQuery)
    {
        var response = await Client.GetAsync($"{GovernanceUrl}/{pathAndQuery}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // Behaviour over real rows ------------------------------------------------------------------------------------

    [Fact]
    public async Task GatingGaps_OverRealRows_ListsTheItemsThatStraddleAGatedAndAnUngatedCollection()
    {
        var gated = await CreateCollectionAsync();
        var onlyDisabled = await CreateCollectionAsync();
        var bare = await CreateCollectionAsync();
        await CreateRuleAsync(enabled: true, gated.Id);
        await CreateRuleAsync(enabled: false, onlyDisabled.Id);
        await CreateCipherAsync(gated.Id);
        var gapped = await CreateCipherAsync(gated.Id, bare.Id);
        await CreateCipherAsync(onlyDisabled.Id);
        var trashed = await CreateCipherAsync(gated.Id, bare.Id);
        await Factory.GetService<ICipherRepository>()
            .SoftDeleteByIdsOrganizationIdAsync([trashed.Id], Organization.Id);

        var gaps = await GetJsonAsync("gating-gaps");

        // The trashed twin of the gapped item is excluded.
        Assert.Equal(1, gaps["totalCount"]!.GetValue<int>());
        var gap = Assert.Single(gaps["data"]!.AsArray())!;
        Assert.Equal(gapped.Id, gap["cipherId"]!.GetValue<Guid>());
        Assert.Equal([gated.Id], gap["gatedCollectionIds"]!.AsArray().Select(n => n!.GetValue<Guid>()));
        Assert.Equal([bare.Id], gap["ungatedCollectionIds"]!.AsArray().Select(n => n!.GetValue<Guid>()));
        Assert.Single(gap["gatingRuleIds"]!.AsArray());
    }

    [Fact]
    public async Task GatingGaps_EmptyOrganization_IsAnEmptyList()
    {
        var gaps = await GetJsonAsync("gating-gaps");

        Assert.Equal(0, gaps["totalCount"]!.GetValue<int>());
        Assert.Empty(gaps["data"]!.AsArray());
    }
}
