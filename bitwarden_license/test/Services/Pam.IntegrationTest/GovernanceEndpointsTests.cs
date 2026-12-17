using System.Globalization;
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
using Bit.Pam.Entities;
using Bit.Pam.Repositories;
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
        "summary",
        "coverage/collections",
        "gating-gaps",
        "activity",
        "rule-changes",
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
    [InlineData("summary")]
    [InlineData("coverage/collections")]
    [InlineData("activity")]
    [InlineData("rule-changes")]
    public async Task Read_ARangeWiderThanRetention_IsBadRequest(string route)
    {
        var start = Uri.EscapeDataString(DateTime.UtcNow.AddDays(-200).ToString("o", CultureInfo.InvariantCulture));

        var response = await Client.GetAsync($"{GovernanceUrl}/{route}?start={start}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("activity?bucket=hour")]
    [InlineData("coverage/collections?pageSize=0")]
    [InlineData("coverage/collections?pageSize=501")]
    [InlineData("gating-gaps?continuationToken=nonsense")]
    [InlineData("rule-changes?continuationToken=nonsense")]
    public async Task Read_InvalidQuery_IsBadRequest(string pathAndQuery)
    {
        var response = await Client.GetAsync($"{GovernanceUrl}/{pathAndQuery}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // Behaviour over real rows ------------------------------------------------------------------------------------

    [Fact]
    public async Task Summary_EmptyOrganization_IsAllZero()
    {
        var summary = await GetJsonAsync("summary");

        Assert.Equal("governanceSummary", summary["object"]!.GetValue<string>());
        Assert.Equal(0, summary["collections"]!["total"]!.GetValue<int>());
        Assert.Equal(0, summary["items"]!["total"]!.GetValue<int>());
        Assert.Equal(0, summary["gatingGaps"]!["count"]!.GetValue<int>());
        Assert.Equal(0, summary["leases"]!["active"]!.GetValue<int>());
        Assert.Equal(300, summary["leases"]!["endingSoonThresholdSeconds"]!.GetValue<int>());
        Assert.Equal(0, summary["approvals"]!["pending"]!.GetValue<int>());
        Assert.Null(summary["approvals"]!["oldestPendingAt"]);
        Assert.Equal(0, summary["rotation"]!["configs"]!.GetValue<int>());
        Assert.EndsWith("Z", summary["generatedAt"]!.GetValue<string>());
    }

    [Fact]
    public async Task Summary_OverRealRows_CountsCoverageGapsAndRules()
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

        var summary = await GetJsonAsync("summary");

        Assert.Equal(3, summary["collections"]!["total"]!.GetValue<int>());
        Assert.Equal(1, summary["collections"]!["governed"]!.GetValue<int>());
        Assert.Equal(2, summary["collections"]!["ungoverned"]!.GetValue<int>());
        Assert.Equal(1, summary["collections"]!["coveredOnlyByDisabledRule"]!.GetValue<int>());
        Assert.Equal(3, summary["items"]!["total"]!.GetValue<int>());
        Assert.Equal(2, summary["items"]!["governed"]!.GetValue<int>());
        Assert.Equal(2, summary["rules"]!["total"]!.GetValue<int>());
        Assert.Equal(1, summary["rules"]!["enabled"]!.GetValue<int>());
        // The trashed twin of the gapped item is excluded.
        Assert.Equal(1, summary["gatingGaps"]!["count"]!.GetValue<int>());
        Assert.Equal(2, summary["ruleChanges"]!["created"]!.GetValue<int>());

        var gaps = (await GetJsonAsync("gating-gaps"))["data"]!.AsArray();
        var gap = Assert.Single(gaps)!;
        Assert.Equal(gapped.Id, gap["cipherId"]!.GetValue<Guid>());
        Assert.Equal([gated.Id], gap["gatedCollectionIds"]!.AsArray().Select(n => n!.GetValue<Guid>()));
        Assert.Equal([bare.Id], gap["ungatedCollectionIds"]!.AsArray().Select(n => n!.GetValue<Guid>()));
        Assert.Single(gap["gatingRuleIds"]!.AsArray());
    }

    [Fact]
    public async Task CollectionCoverage_ListsIdsAndCounts_AndFiltersUngoverned()
    {
        var gated = await CreateCollectionAsync();
        var bare = await CreateCollectionAsync();
        await CreateRuleAsync(enabled: true, gated.Id);
        await CreateCipherAsync(bare.Id);
        await CreateCipherAsync(bare.Id);

        var all = await GetJsonAsync("coverage/collections");
        var ungoverned = await GetJsonAsync("coverage/collections?ungovernedOnly=true");

        Assert.Equal(2, all["totalCount"]!.GetValue<int>());
        Assert.Equal(1, ungoverned["totalCount"]!.GetValue<int>());
        var row = Assert.Single(ungoverned["data"]!.AsArray())!;
        Assert.Equal(bare.Id, row["collectionId"]!.GetValue<Guid>());
        Assert.Equal(2, row["itemCount"]!.GetValue<int>());
        Assert.False(row["governed"]!.GetValue<bool>());
        Assert.False(row["coveredOnlyByDisabledRule"]!.GetValue<bool>());
        Assert.Equal(0, row["sensitiveItemCount"]!.GetValue<int>());
        Assert.True(all["credentialAccessIncluded"]!.GetValue<bool>());
        // Ids and numbers only: no name leaks.
        Assert.Equal(
            ["collectionId", "coveredOnlyByDisabledRule", "governed", "itemCount", "object", "sensitiveItemCount"],
            ((JsonObject)row).Select(p => p.Key).Order().ToList());
    }

    [Fact]
    public async Task CollectionCoverage_PagesWithContinuationTokens()
    {
        for (var i = 0; i < 3; i++)
        {
            await CreateCollectionAsync();
        }

        var first = await GetJsonAsync("coverage/collections?pageSize=2");
        var token = first["continuationToken"]!.GetValue<string>();
        var second = await GetJsonAsync($"coverage/collections?pageSize=2&continuationToken={Uri.EscapeDataString(token)}");

        Assert.Equal(2, first["data"]!.AsArray().Count);
        Assert.Single(second["data"]!.AsArray());
        Assert.Null(second["continuationToken"]);
        Assert.Equal(3, second["totalCount"]!.GetValue<int>());
    }

    [Fact]
    public async Task RuleChanges_ComeBackAsIdsKindsAndDatesWithNoActor()
    {
        var collection = await CreateCollectionAsync();
        var ruleId = await CreateRuleAsync(enabled: true, collection.Id);
        (await Client.DeleteAsync($"organizations/{Organization.Id}/access-rules/{ruleId}")).EnsureSuccessStatusCode();

        var changes = await GetJsonAsync("rule-changes");

        Assert.Equal(2, changes["totalCount"]!.GetValue<int>());
        var rows = changes["data"]!.AsArray();
        Assert.Equal(["ruleDeleted", "ruleCreated"], rows.Select(r => r!["kind"]!.GetValue<string>()));
        Assert.All(rows, r => Assert.Equal(ruleId, r!["ruleId"]!.GetValue<Guid>()));
        Assert.All(rows, r => Assert.EndsWith("Z", r!["date"]!.GetValue<string>()));
        Assert.All(rows, r => Assert.Equal(
            ["date", "kind", "object", "ruleId"], ((JsonObject)r!).Select(p => p.Key).Order().ToList()));
        Assert.False(changes["truncated"]!.GetValue<bool>());
    }

    [Fact]
    public async Task WithTheAuditKillSwitchOn_RuleChangesAreWithdrawn_AndTheSummaryOmitsThem()
    {
        FeatureService.IsEnabled(FeatureFlagKeys.PamDisableSqlAuditLogging).Returns(true);

        var response = await Client.GetAsync($"{GovernanceUrl}/rule-changes");
        var summary = await GetJsonAsync("summary");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null(summary["ruleChanges"]);
        Assert.False(summary["items"]!["credentialAccessIncluded"]!.GetValue<bool>());
    }

    [Fact]
    public async Task WithRotationNotEntitled_TheSummaryRotationIsNull()
    {
        FeatureService.IsEnabled(FeatureFlagKeys.PamAccessConnector).Returns(false);

        var summary = await GetJsonAsync("summary");

        Assert.Null(summary["rotation"]);
    }

    [Fact]
    public async Task Activity_IsZeroFilledPerUtcDay_AndCountsAPendingRequestToday()
    {
        var collection = await CreateCollectionAsync();
        var cipher = await CreateCipherAsync(collection.Id);
        var owner = await Factory.GetService<IUserRepository>().GetByEmailAsync(OwnerEmail);
        var now = DateTime.UtcNow;
        var request = new AccessRequest
        {
            OrganizationId = Organization.Id,
            CollectionId = collection.Id,
            CipherId = cipher.Id,
            RequesterId = owner!.Id,
            NotBefore = now,
            NotAfter = now.AddHours(2),
            Reason = "incident",
            Action = Bit.Pam.Enums.AccessRequestAction.None,
            CreationDate = now,
        };
        request.SetNewId();
        await Factory.GetService<IAccessRequestRepository>().CreateAsync(request);

        var activity = await GetJsonAsync("activity");
        var summary = await GetJsonAsync("summary");

        Assert.Equal("day", activity["bucket"]!.GetValue<string>());
        var points = activity["data"]!.AsArray();
        Assert.Equal(31, points.Count);
        Assert.Equal(DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), points[^1]!["date"]!.GetValue<string>());
        Assert.Equal(1, points[^1]!["requested"]!.GetValue<int>());
        Assert.Equal(0, points.Sum(p => p!["approved"]!.GetValue<int>()));
        Assert.Equal(1, summary["approvals"]!["pending"]!.GetValue<int>());
        Assert.NotNull(summary["approvals"]!["oldestPendingAt"]);
    }
}
