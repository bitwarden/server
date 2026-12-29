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
/// The governance routes over the real request pipeline (the Api host over in-memory SQLite): who may read them, when
/// they are withdrawn, and what comes back from real rows.
/// </summary>
public class GovernanceEndpointsTests(ApiApplicationFactory factory)
    : AccessRuleIntegrationTestBase(factory, "pam-governance")
{
    private string GovernanceUrl => $"organizations/{Organization.Id}/governance-coverage";

    public static TheoryData<string> Routes => new()
    {
        "summary",
        "gating-gaps",
    };

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        FeatureService.IsEnabled(FeatureFlagKeys.PamGovernanceCoverage).Returns(true);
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

    private async Task<Collection> CreateCollectionAsync(CollectionType type = CollectionType.SharedCollection)
    {
        var collection = new Collection { OrganizationId = Organization.Id, Name = "2.encrypted-name", Type = type };
        collection.SetNewId();
        await Factory.GetService<ICollectionRepository>().CreateAsync(collection, null, null);
        return collection;
    }

    private async Task<Cipher> CreateCipherAsync(params Guid[] collectionIds)
    {
        var cipher = new Cipher { Type = CipherType.Login, OrganizationId = Organization.Id, Data = "{}" };
        cipher.SetNewId();
        var ciphers = Factory.GetService<ICipherRepository>();
        if (collectionIds.Length == 0)
        {
            await ciphers.CreateAsync(cipher);
        }
        else
        {
            await ciphers.CreateAsync(cipher, collectionIds);
        }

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

    private static void AssertCounts(JsonNode? node, params (string Name, int Value)[] expected)
    {
        var counts = Assert.IsType<JsonObject>(node);
        Assert.Equal(expected.Select(e => e.Name), counts.Select(p => p.Key));
        Assert.All(expected, e => Assert.Equal(e.Value, counts[e.Name]!.GetValue<int>()));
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
        // No collection access, no ManageAccessRules, no AccessEventLogs: the figures are organization-wide counts.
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
        var (otherOrganization, _) = await OrganizationTestHelpers.SignUpAsync(Factory,
            plan: Bit.Core.Billing.Enums.PlanType.EnterpriseAnnually, ownerEmail: otherOwnerEmail,
            passwordManagerSeats: 10, paymentMethod: PaymentMethodType.Card);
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

    // Entitlement and feature flags --------------------------------------------------------------------------------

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
    public async Task Read_WithTheGovernanceCoverageFlagOff_IsNotFound(string route)
    {
        FeatureService.IsEnabled(FeatureFlagKeys.PamGovernanceCoverage).Returns(false);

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

    // Behaviour over real rows ------------------------------------------------------------------------------------

    [Fact]
    public async Task Summary_EmptyOrganization_IsAllZero()
    {
        var summary = await GetJsonAsync("summary");

        Assert.Equal(["object", "collections", "items", "rules"], summary.Select(p => p.Key));
        Assert.Equal("governanceSummary", summary["object"]!.GetValue<string>());
        AssertCounts(summary["collections"], ("total", 0), ("gated", 0), ("ungated", 0));
        AssertCounts(summary["items"], ("total", 0), ("gated", 0), ("ungated", 0), ("gapped", 0));
        AssertCounts(summary["rules"], ("enabled", 0));
    }

    [Fact]
    public async Task Summary_OverRealRows_CountsCollectionsItemsAndEnabledRules()
    {
        var gated = await CreateCollectionAsync();
        var onlyDisabled = await CreateCollectionAsync();
        var bare = await CreateCollectionAsync();
        var myItems = await CreateCollectionAsync(CollectionType.DefaultUserCollection);
        await CreateRuleAsync(enabled: true, gated.Id);
        await CreateRuleAsync(enabled: false, onlyDisabled.Id);

        await CreateCipherAsync(gated.Id);              // gated
        await CreateCipherAsync(gated.Id, bare.Id);     // gapped
        await CreateCipherAsync(gated.Id, myItems.Id);  // gapped through a default user collection
        await CreateCipherAsync(onlyDisabled.Id);       // ungated: its only rule is disabled
        await CreateCipherAsync(myItems.Id);            // only in a default user collection: not counted
        await CreateCipherAsync();                      // in no collection: not counted
        var trashed = await CreateCipherAsync(gated.Id, bare.Id);
        await Factory.GetService<ICipherRepository>()
            .SoftDeleteByIdsOrganizationIdAsync([trashed.Id], Organization.Id);

        var summary = await GetJsonAsync("summary");

        // The default user collection is not a shared collection, and the items only in it, in none, or in the trash
        // are in no count.
        AssertCounts(summary["collections"], ("total", 3), ("gated", 1), ("ungated", 2));
        AssertCounts(summary["items"], ("total", 4), ("gated", 1), ("ungated", 3), ("gapped", 2));
        AssertCounts(summary["rules"], ("enabled", 1));
    }

    [Fact]
    public async Task Summary_EveryRuleDisabled_ReportsNoEnabledRule_AndNothingGated()
    {
        var first = await CreateCollectionAsync();
        var second = await CreateCollectionAsync();
        await CreateRuleAsync(enabled: false, first.Id);
        await CreateRuleAsync(enabled: false, second.Id);
        await CreateCipherAsync(first.Id, second.Id);

        var summary = await GetJsonAsync("summary");

        AssertCounts(summary["collections"], ("total", 2), ("gated", 0), ("ungated", 2));
        AssertCounts(summary["items"], ("total", 1), ("gated", 0), ("ungated", 1), ("gapped", 0));
        AssertCounts(summary["rules"], ("enabled", 0));
    }

    [Fact]
    public async Task GatingGaps_EmptyOrganization_IsAnEmptyList()
    {
        var response = await GetJsonAsync("gating-gaps");

        Assert.Equal("list", response["object"]!.GetValue<string>());
        Assert.Empty(response["data"]!.AsArray());
        Assert.Null(response["continuationToken"]);
    }

    [Fact]
    public async Task GatingGaps_OverRealRows_ListsOnlyTheGappedItems_AsIds()
    {
        var gated = await CreateCollectionAsync();
        var bare = await CreateCollectionAsync();
        var myItems = await CreateCollectionAsync(CollectionType.DefaultUserCollection);
        var ruleId = await CreateRuleAsync(enabled: true, gated.Id);

        await CreateCipherAsync(gated.Id);
        await CreateCipherAsync(bare.Id);
        await CreateCipherAsync(myItems.Id);
        var throughShared = await CreateCipherAsync(gated.Id, bare.Id);
        var throughMyItems = await CreateCipherAsync(gated.Id, myItems.Id);
        var trashed = await CreateCipherAsync(gated.Id, bare.Id);
        await Factory.GetService<ICipherRepository>()
            .SoftDeleteByIdsOrganizationIdAsync([trashed.Id], Organization.Id);

        var response = await GetJsonAsync("gating-gaps");

        var gaps = response["data"]!.AsArray().Select(g => g!.AsObject()).ToList();
        Assert.Equal(
            new[] { throughShared.Id, throughMyItems.Id }.Order(),
            gaps.Select(g => g["cipherId"]!.GetValue<Guid>()).Order());
        Assert.All(gaps, gap =>
        {
            Assert.Equal(
                ["cipherId", "gatedCollectionIds", "gatingRuleIds", "object", "ungatedCollectionIds"],
                gap.Select(p => p.Key).Order(StringComparer.Ordinal));
            Assert.Equal(gated.Id, Assert.Single(gap["gatedCollectionIds"]!.AsArray())!.GetValue<Guid>());
            Assert.Equal(ruleId, Assert.Single(gap["gatingRuleIds"]!.AsArray())!.GetValue<Guid>());
        });

        var ungatedByCipher = gaps.ToDictionary(
            g => g["cipherId"]!.GetValue<Guid>(),
            g => Assert.Single(g["ungatedCollectionIds"]!.AsArray())!.GetValue<Guid>());
        Assert.Equal(bare.Id, ungatedByCipher[throughShared.Id]);
        Assert.Equal(myItems.Id, ungatedByCipher[throughMyItems.Id]);
    }

    [Fact]
    public async Task GatingGaps_ItemsOnlyInDefaultUserCollections_IsAnEmptyList()
    {
        var gatedMyItems = await CreateCollectionAsync(CollectionType.DefaultUserCollection);
        var bareMyItems = await CreateCollectionAsync(CollectionType.DefaultUserCollection);
        await CreateRuleAsync(enabled: true, gatedMyItems.Id);

        await CreateCipherAsync(gatedMyItems.Id);
        await CreateCipherAsync(bareMyItems.Id);
        await CreateCipherAsync(gatedMyItems.Id, bareMyItems.Id); // gated and ungated, but in no shared collection

        var response = await GetJsonAsync("gating-gaps");
        var summary = await GetJsonAsync("summary");

        Assert.Empty(response["data"]!.AsArray());
        AssertCounts(summary["items"], ("total", 0), ("gated", 0), ("ungated", 0), ("gapped", 0));
    }
}
