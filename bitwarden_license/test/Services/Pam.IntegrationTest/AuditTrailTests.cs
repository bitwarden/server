using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Bit.Api.IntegrationTest.Factories;
using Bit.Api.IntegrationTest.Helpers;
using Bit.Core;
using Bit.Core.AdminConsole.AbilitiesCache;
using Bit.Core.Enums;
using Bit.Core.Models.Data;
using Bit.Core.Repositories;
using Bit.Core.Vault.Entities;
using Bit.Core.Vault.Enums;
using Bit.Core.Vault.Repositories;
using Bit.Pam.Enums;
using Bit.Pam.Models;
using Bit.Pam.Repositories;
using Bit.Test.Common.Helpers;
using NSubstitute;
using Xunit;

namespace Bit.Services.Pam.IntegrationTest;

/// <summary>The access-audit trail over the real request pipeline, round-tripping through SQLite.</summary>
public class AuditTrailTests(ApiApplicationFactory factory)
    : AccessRuleIntegrationTestBase(factory, "pam-audit-trail")
{
    private string AuditUrl => $"organizations/{Organization.Id}/audit";

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        // The feature service is class-scoped, so reset the kill switch.
        FeatureService.IsEnabled(FeatureFlagKeys.PamDisableSqlAuditLogging).Returns(false);
        await LoginHelper.LoginAsync(OwnerEmail);
    }

    [Fact]
    public async Task Audit_AnEmptyStore_ReturnsAnEmptyList()
    {
        var trail = await GetJsonAsync(AuditUrl);

        Assert.Equal("list", trail["object"]!.GetValue<string>());
        Assert.Empty(trail["data"]!.AsArray());
    }

    [Fact]
    public async Task Audit_AWrittenEvent_ComesBackWithTheActorNameSnapshotted()
    {
        var owner = await Factory.GetService<IUserRepository>().GetByEmailAsync(OwnerEmail);
        var occurredAt = DateTime.UtcNow.AddMinutes(-1);
        await Factory.GetService<IAccessAuditEventRepository>().CreateAsync(new AccessAuditEventData
        {
            Kind = AccessAuditEventKind.RequestApproved,
            Phase = AccessAuditEventPhase.Outcome,
            OccurredDate = occurredAt,
            OrganizationId = Organization.Id,
            ActorId = owner!.Id,
            RequesterId = owner.Id,
            Detail = "approved for the incident",
        });

        var trail = await GetJsonAsync(AuditUrl);

        var row = Assert.Single(trail["data"]!.AsArray())!;
        Assert.Equal("accessAuditEvent", row["object"]!.GetValue<string>());
        Assert.Equal("requestApproved", row["kind"]!.GetValue<string>());
        Assert.Equal(Organization.Id, row["organizationId"]!.GetValue<Guid>());
        Assert.Equal(owner.Id, row["actorId"]!.GetValue<Guid>());
        Assert.Equal("approved for the incident", row["detail"]!.GetValue<string>());
        Assert.Equal(owner.Email, row["actorEmail"]!.GetValue<string>());
        Assert.Equal(owner.Email, row["requesterEmail"]!.GetValue<string>());
        Assert.False(row["automated"]!.GetValue<bool>());
        Assert.False(row["incomplete"]!.GetValue<bool>());
        Assert.EndsWith("Z", row["occurredAt"]!.GetValue<string>());
    }

    [Fact]
    public async Task Audit_APairAndAnOrphanAttempt_CollapseToOneRowEach()
    {
        var repository = Factory.GetService<IAccessAuditEventRepository>();
        var completed = new AccessAuditEventData
        {
            Kind = AccessAuditEventKind.LeaseActivated,
            OccurredDate = DateTime.UtcNow.AddMinutes(-2),
            OrganizationId = Organization.Id,
        };
        await repository.CreateAsync(completed with { Phase = AccessAuditEventPhase.Attempt });
        await repository.CreateAsync(completed with { Phase = AccessAuditEventPhase.Outcome });
        await repository.CreateAsync(new AccessAuditEventData
        {
            Kind = AccessAuditEventKind.LeaseRevoked,
            Phase = AccessAuditEventPhase.Attempt,
            OccurredDate = DateTime.UtcNow.AddMinutes(-1),
            OrganizationId = Organization.Id,
        });

        var rows = (await GetJsonAsync(AuditUrl))["data"]!.AsArray();

        Assert.Equal(2, rows.Count);
        // Newest first.
        Assert.Equal("leaseRevoked", rows[0]!["kind"]!.GetValue<string>());
        Assert.True(rows[0]!["incomplete"]!.GetValue<bool>());
        Assert.Equal("leaseActivated", rows[1]!["kind"]!.GetValue<string>());
        Assert.False(rows[1]!["incomplete"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Audit_RuleCreateUpdateDelete_AreRecordedWithTheRuleName()
    {
        var created = await Client.PostAsJsonAsync(
            $"organizations/{Organization.Id}/access-rules",
            new
            {
                name = "Production database",
                enabled = true,
                conditions = JsonNode.Parse("""[{"kind":"human_approval","approverCount":1}]"""),
                collections = Array.Empty<Guid>(),
            });
        await Assert.SuccessResponseAsync(created);
        var ruleId = (await created.Content.ReadFromJsonAsync<JsonObject>())!["id"]!.GetValue<Guid>();

        var renamed = await Client.PutAsJsonAsync(
            $"organizations/{Organization.Id}/access-rules/{ruleId}",
            new
            {
                name = "Production database (paused)",
                enabled = false,
                conditions = JsonNode.Parse("""[{"kind":"human_approval","approverCount":1}]"""),
                collections = Array.Empty<Guid>(),
            });
        await Assert.SuccessResponseAsync(renamed);

        var deleted = await Client.DeleteAsync($"organizations/{Organization.Id}/access-rules/{ruleId}");
        await Assert.SuccessResponseAsync(deleted);

        var rows = (await GetJsonAsync(AuditUrl))["data"]!.AsArray();

        var owner = await Factory.GetService<IUserRepository>().GetByEmailAsync(OwnerEmail);
        var byKind = rows.ToDictionary(row => row!["kind"]!.GetValue<string>(), row => row!);
        Assert.Equal(3, rows.Count);

        // Each event carries the rule name as of that event.
        Assert.Equal("Production database", byKind["ruleCreated"]["ruleName"]!.GetValue<string>());
        Assert.Equal("Production database (paused)", byKind["ruleUpdated"]["ruleName"]!.GetValue<string>());
        Assert.Equal("Production database (paused)", byKind["ruleDeleted"]["ruleName"]!.GetValue<string>());

        Assert.All(byKind.Values, row =>
        {
            Assert.Equal(ruleId, row["ruleId"]!.GetValue<Guid>());
            Assert.Equal(owner!.Id, row["actorId"]!.GetValue<Guid>());
            Assert.False(row["automated"]!.GetValue<bool>());
            Assert.False(row["incomplete"]!.GetValue<bool>());
        });
    }

    [Fact]
    public async Task Audit_AnEventRecordedInARequest_CarriesTheRequestsIpAddressAndDeviceType()
    {
        using var create = new HttpRequestMessage(HttpMethod.Post, $"organizations/{Organization.Id}/access-rules")
        {
            Content = JsonContent.Create(new
            {
                name = "Production database",
                enabled = true,
                conditions = JsonNode.Parse("""[{"kind":"human_approval","approverCount":1}]"""),
                collections = Array.Empty<Guid>(),
            }),
        };
        create.Headers.Add("X-Connecting-IP", "203.0.113.7");
        create.Headers.Add("Device-Type", ((int)DeviceType.ChromeBrowser).ToString(System.Globalization.CultureInfo.InvariantCulture));
        await Assert.SuccessResponseAsync(await Client.SendAsync(create));

        var row = Assert.Single((await GetJsonAsync(AuditUrl))["data"]!.AsArray())!;

        Assert.Equal("ruleCreated", row["kind"]!.GetValue<string>());
        Assert.Equal("203.0.113.7", row["ipAddress"]!.GetValue<string>());
        Assert.Equal((int)DeviceType.ChromeBrowser, row["deviceType"]!.GetValue<int>());
    }

    [Fact]
    public async Task Audit_AnOrganizationTheCallerIsNotIn_ReturnsForbidden()
    {
        var response = await Client.GetAsync($"organizations/{Guid.NewGuid()}/audit");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Audit_AsPlainMember_ReturnsForbidden()
    {
        var (memberEmail, _) = await OrganizationTestHelpers.CreateNewUserWithAccountAsync(Factory,
            Organization.Id, OrganizationUserType.User);
        await LoginHelper.LoginAsync(memberEmail);

        var response = await Client.GetAsync(AuditUrl);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Audit_AsProviderUserForTheOrganization_ReturnsForbidden()
    {
        await LoginAsProviderForOrganizationAsync();

        var response = await Client.GetAsync(AuditUrl);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Audit_AsCustomUserWithAccessEventLogs_ReturnsTheTrail()
    {
        var (customEmail, _) = await OrganizationTestHelpers.CreateNewUserWithAccountAsync(Factory,
            Organization.Id, OrganizationUserType.Custom, new Permissions { AccessEventLogs = true });
        await LoginHelper.LoginAsync(customEmail);

        var response = await Client.GetAsync(AuditUrl);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Audit_WithSqlAuditLoggingDisabled_WritesNothingAndWithdrawsTheTrail()
    {
        FeatureService.IsEnabled(FeatureFlagKeys.PamDisableSqlAuditLogging).Returns(true);

        var created = await Client.PostAsJsonAsync(
            $"organizations/{Organization.Id}/access-rules",
            new
            {
                name = "Production database",
                enabled = true,
                conditions = JsonNode.Parse("""[{"kind":"human_approval","approverCount":1}]"""),
                collections = Array.Empty<Guid>(),
            });
        // The rule write itself still succeeds.
        await Assert.SuccessResponseAsync(created);

        var stored = await Factory.GetService<IAccessAuditEventRepository>()
            .GetPageByOrganizationIdAsync(Organization.Id, new AccessAuditTrailFilter
            {
                Since = DateTime.UtcNow.AddDays(-1),
                Until = DateTime.UtcNow.AddMinutes(1),
                PageSize = 50,
            });
        Assert.Empty(stored);

        var trail = await Client.GetAsync(AuditUrl);
        Assert.Equal(HttpStatusCode.NotFound, trail.StatusCode);
    }

    [Fact]
    public async Task Submit_RefusedByIpAllowlist_RecordsSubmissionRejected()
    {
        // Rules gate only in an organization with Privileged Controls; the claim is read at login.
        Organization.UsePam = true;
        await Factory.GetService<IOrganizationRepository>().UpsertAsync(Organization);
        await Factory.GetService<IOrganizationAbilityCacheService>()
            .UpsertOrganizationAbilityAsync(Organization, CancellationToken.None);

        var ownerId = (await Factory.GetService<IUserRepository>().GetByEmailAsync(OwnerEmail))!.Id;
        var organizationUserRepository = Factory.GetService<IOrganizationUserRepository>();
        var ownerMembership = await organizationUserRepository.GetByOrganizationAsync(Organization.Id, ownerId);
        // The submit's license gate needs the requester to hold a PAM seat.
        ownerMembership!.AccessPam = true;
        await organizationUserRepository.ReplaceAsync(ownerMembership);
        // The submit reads the cipher as the requester, so the owner needs direct access to the collection.
        var gated = await OrganizationTestHelpers.CreateCollectionAsync(Factory, Organization.Id, "Gated",
            users: [new CollectionAccessSelection { Id = ownerMembership.Id, ReadOnly = false, HidePasswords = false, Manage = true }]);
        var cipher = new Cipher { Type = CipherType.Login, OrganizationId = Organization.Id, Data = "{}" };
        await Factory.GetService<ICipherRepository>().CreateAsync(cipher, [gated.Id]);

        await LoginHelper.LoginAsync(OwnerEmail);
        // No human_approval condition, so the rule approves automatically and its allowlist decides.
        var rule = await Client.PostAsJsonAsync(AccessRulesUrl, new
        {
            name = "Office network only",
            enabled = true,
            conditions = JsonNode.Parse("""[{"kind":"ip_allowlist","cidrs":["10.0.0.0/8"]}]"""),
            collections = new[] { gated.Id },
        });
        await Assert.SuccessResponseAsync(rule);

        // The test client's address is never in 10.0.0.0/8, and an unknown address fails closed.
        var submit = await Client.PostAsJsonAsync($"leases/ciphers/{cipher.Id}", new { durationSeconds = 3600 });

        Assert.Equal(HttpStatusCode.BadRequest, submit.StatusCode);

        var stored = await Factory.GetService<IAccessAuditEventRepository>()
            .GetPageByOrganizationIdAsync(Organization.Id, new AccessAuditTrailFilter
            {
                Since = DateTime.UtcNow.AddDays(-1),
                Until = DateTime.UtcNow.AddMinutes(1),
                PageSize = 50,
            });
        var rejected = Assert.Single(stored, e => e.Kind == AccessAuditEventKind.RequestSubmissionRejected);
        Assert.Equal(AccessAuditEventPhase.Outcome, rejected.Phase);
        Assert.Equal("NotWithinIpRange", rejected.Detail);
        Assert.Equal(cipher.Id, rejected.CipherId);
        Assert.Null(rejected.AccessRequestId);
        Assert.Null(rejected.ActorId);
        Assert.Null(rejected.AccessRuleId);
        Assert.DoesNotContain(stored, e => e.Kind == AccessAuditEventKind.RequestSubmitted);

        var requests = await Factory.GetService<IAccessRequestRepository>()
            .GetManyByRequesterIdAsync(ownerId, null, DateTime.UtcNow);
        Assert.Empty(requests);
    }

    [Fact]
    public async Task Audit_WithAKindFilter_ReturnsOnlyTheMatchingRows()
    {
        var repository = Factory.GetService<IAccessAuditEventRepository>();
        var refused = new AccessAuditEventData
        {
            Kind = AccessAuditEventKind.LeaseActivated,
            OccurredDate = DateTime.UtcNow.AddMinutes(-2),
            OrganizationId = Organization.Id,
        };
        await repository.CreateAsync(refused with { Phase = AccessAuditEventPhase.Attempt });
        await repository.CreateAsync(refused with
        {
            Kind = AccessAuditEventKind.LeaseActivationRejected,
            Phase = AccessAuditEventPhase.Outcome,
        });
        await repository.CreateAsync(new AccessAuditEventData
        {
            Kind = AccessAuditEventKind.RequestSubmitted,
            Phase = AccessAuditEventPhase.Outcome,
            OccurredDate = DateTime.UtcNow.AddMinutes(-1),
            OrganizationId = Organization.Id,
        });

        var rejected = (await GetJsonAsync($"{AuditUrl}?kind=leaseActivationRejected"))["data"]!.AsArray();
        var activated = (await GetJsonAsync($"{AuditUrl}?kind=leaseActivated"))["data"]!.AsArray();
        var either = (await GetJsonAsync(
            $"{AuditUrl}?kind=leaseActivationRejected&kind=requestSubmitted"))["data"]!.AsArray();

        Assert.Equal("leaseActivationRejected", Assert.Single(rejected)!["kind"]!.GetValue<string>());
        Assert.Empty(activated);
        // Values within a dimension are OR-ed.
        Assert.Equal(2, either.Count);
    }

    [Fact]
    public async Task Audit_WithARangeThatExcludesTheEvent_ReturnsNothing()
    {
        await Factory.GetService<IAccessAuditEventRepository>().CreateAsync(new AccessAuditEventData
        {
            Kind = AccessAuditEventKind.RequestSubmitted,
            Phase = AccessAuditEventPhase.Outcome,
            OccurredDate = DateTime.UtcNow.AddDays(-10),
            OrganizationId = Organization.Id,
        });

        var inRange = (await GetJsonAsync($"{AuditUrl}?start={Iso(DateTime.UtcNow.AddDays(-11))}"))["data"]!.AsArray();
        var outOfRange = (await GetJsonAsync($"{AuditUrl}?start={Iso(DateTime.UtcNow.AddDays(-2))}"))["data"]!.AsArray();

        Assert.Single(inRange);
        Assert.Empty(outOfRange);
    }

    [Fact]
    public async Task Audit_MoreThanOnePage_CarriesAContinuationTokenAndPagesThroughExactlyOnce()
    {
        var repository = Factory.GetService<IAccessAuditEventRepository>();
        var occurredAt = DateTime.UtcNow.AddMinutes(-5);
        var requestIds = new List<Guid>();
        for (var i = 0; i < 51; i++)
        {
            var requestId = Guid.NewGuid();
            requestIds.Add(requestId);
            await repository.CreateAsync(new AccessAuditEventData
            {
                Kind = AccessAuditEventKind.CredentialAccessed,
                Phase = AccessAuditEventPhase.Outcome,
                // Same instant for all, so the page boundary falls inside a tie.
                OccurredDate = occurredAt,
                OrganizationId = Organization.Id,
                AccessRequestId = requestId,
            });
        }

        var seen = new List<Guid>();
        string? token = null;
        for (var page = 0; page < 10; page++)
        {
            var url = token == null ? AuditUrl : $"{AuditUrl}?continuationToken={Uri.EscapeDataString(token)}";
            var body = await GetJsonAsync(url);
            seen.AddRange(body["data"]!.AsArray().Select(row => row!["requestId"]!.GetValue<Guid>()));
            token = body["continuationToken"]?.GetValue<string>();
            if (token == null)
            {
                break;
            }
        }

        Assert.Null(token);
        Assert.Equal(requestIds.Count, seen.Count);
        Assert.Equal(requestIds.Order(), seen.Order());
    }

    [Fact]
    public async Task Audit_ASinglePage_CarriesNoContinuationToken()
    {
        await Factory.GetService<IAccessAuditEventRepository>().CreateAsync(new AccessAuditEventData
        {
            Kind = AccessAuditEventKind.RequestSubmitted,
            Phase = AccessAuditEventPhase.Outcome,
            OccurredDate = DateTime.UtcNow.AddMinutes(-1),
            OrganizationId = Organization.Id,
        });

        var body = await GetJsonAsync(AuditUrl);

        Assert.Single(body["data"]!.AsArray());
        Assert.True(body["continuationToken"] == null || body["continuationToken"]!.GetValue<string?>() == null);
    }

    [Theory]
    [InlineData("?kind=notAKind")]
    [InlineData("?continuationToken=forged")]
    public async Task Audit_WithAParameterItCannotHonour_Returns400(string query)
    {
        var response = await Client.GetAsync($"{AuditUrl}{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Audit_WithARangeWiderThanRetention_Returns400()
    {
        var response = await Client.GetAsync(
            $"{AuditUrl}?start={Iso(DateTime.UtcNow.AddDays(-120))}&end={Iso(DateTime.UtcNow)}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AuditItems_NamesEverySubjectTheTrailCarries_OncePerSubject()
    {
        var repository = Factory.GetService<IAccessAuditEventRepository>();
        var cipherId = Guid.NewGuid();
        var collectionId = Guid.NewGuid();
        var ruleId = Guid.NewGuid();

        // The same cipher twice, to check it is deduplicated.
        foreach (var kind in new[] { AccessAuditEventKind.LeaseActivated, AccessAuditEventKind.LeaseRevoked })
        {
            await repository.CreateAsync(new AccessAuditEventData
            {
                Kind = kind,
                Phase = AccessAuditEventPhase.Outcome,
                OccurredDate = DateTime.UtcNow.AddMinutes(-2),
                OrganizationId = Organization.Id,
                CipherId = cipherId,
                CollectionId = collectionId,
            });
        }
        await repository.CreateAsync(new AccessAuditEventData
        {
            Kind = AccessAuditEventKind.RuleCreated,
            Phase = AccessAuditEventPhase.Outcome,
            OccurredDate = DateTime.UtcNow.AddMinutes(-1),
            OrganizationId = Organization.Id,
            AccessRuleId = ruleId,
            RuleName = "Production database",
        });

        var items = (await GetJsonAsync($"{AuditUrl}/items"))["data"]!.AsArray();

        Assert.Equal(2, items.Count);
        var cipher = Assert.Single(items, item => item!["cipherId"]?.GetValue<Guid?>() == cipherId)!;
        Assert.Equal(collectionId, cipher["collectionId"]!.GetValue<Guid>());
        // No cipher name: it is vault data.
        Assert.True(cipher["ruleName"] == null || cipher["ruleName"]!.GetValue<string?>() == null);
        var rule = Assert.Single(items, item => item!["ruleId"]?.GetValue<Guid?>() == ruleId)!;
        Assert.Equal("Production database", rule["ruleName"]!.GetValue<string>());
    }

    [Fact]
    public async Task AuditItems_FollowsTheRange()
    {
        var repository = Factory.GetService<IAccessAuditEventRepository>();
        var recentCipherId = Guid.NewGuid();
        var oldCipherId = Guid.NewGuid();

        foreach (var (cipherId, occurredAt) in new[]
                 {
                     (recentCipherId, DateTime.UtcNow.AddMinutes(-1)),
                     (oldCipherId, DateTime.UtcNow.AddDays(-10)),
                 })
        {
            await repository.CreateAsync(new AccessAuditEventData
            {
                Kind = AccessAuditEventKind.LeaseActivated,
                Phase = AccessAuditEventPhase.Outcome,
                OccurredDate = occurredAt,
                OrganizationId = Organization.Id,
                CipherId = cipherId,
            });
        }

        var all = (await GetJsonAsync($"{AuditUrl}/items"))["data"]!.AsArray();
        var narrowed = (await GetJsonAsync(
            $"{AuditUrl}/items?start={Iso(DateTime.UtcNow.AddDays(-2))}"))["data"]!.AsArray();

        Assert.Equal(2, all.Count);
        Assert.Equal(recentCipherId, Assert.Single(narrowed)!["cipherId"]!.GetValue<Guid>());
    }

    [Fact]
    public async Task Audit_WithAnItemFilter_UnionsCiphersWithRules()
    {
        var repository = Factory.GetService<IAccessAuditEventRepository>();
        var cipherId = Guid.NewGuid();
        var ruleId = Guid.NewGuid();

        await repository.CreateAsync(new AccessAuditEventData
        {
            Kind = AccessAuditEventKind.LeaseActivated,
            Phase = AccessAuditEventPhase.Outcome,
            OccurredDate = DateTime.UtcNow.AddMinutes(-2),
            OrganizationId = Organization.Id,
            CipherId = cipherId,
        });
        await repository.CreateAsync(new AccessAuditEventData
        {
            Kind = AccessAuditEventKind.RuleCreated,
            Phase = AccessAuditEventPhase.Outcome,
            OccurredDate = DateTime.UtcNow.AddMinutes(-1),
            OrganizationId = Organization.Id,
            AccessRuleId = ruleId,
            RuleName = "Production database",
        });
        await repository.CreateAsync(new AccessAuditEventData
        {
            Kind = AccessAuditEventKind.RequestSubmitted,
            Phase = AccessAuditEventPhase.Outcome,
            OccurredDate = DateTime.UtcNow,
            OrganizationId = Organization.Id,
        });

        var byCipher = (await GetJsonAsync($"{AuditUrl}?cipherId={cipherId}"))["data"]!.AsArray();
        var byRule = (await GetJsonAsync($"{AuditUrl}?ruleId={ruleId}"))["data"]!.AsArray();
        var byEither = (await GetJsonAsync($"{AuditUrl}?cipherId={cipherId}&ruleId={ruleId}"))["data"]!.AsArray();

        Assert.Equal(cipherId, Assert.Single(byCipher)!["cipherId"]!.GetValue<Guid>());
        Assert.Equal(ruleId, Assert.Single(byRule)!["ruleId"]!.GetValue<Guid>());
        Assert.Equal(2, byEither.Count);
    }

    [Fact]
    public async Task AuditItems_AnOrganizationTheCallerIsNotIn_ReturnsForbidden()
    {
        var response = await Client.GetAsync($"organizations/{Guid.NewGuid()}/audit/items");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task AuditItems_WithSqlAuditLoggingDisabled_WithdrawsTheMenuToo()
    {
        FeatureService.IsEnabled(FeatureFlagKeys.PamDisableSqlAuditLogging).Returns(true);

        var response = await Client.GetAsync($"{AuditUrl}/items");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task AuditItems_WithARangeWiderThanRetention_Returns400()
    {
        var response = await Client.GetAsync(
            $"{AuditUrl}/items?start={Iso(DateTime.UtcNow.AddDays(-120))}&end={Iso(DateTime.UtcNow)}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static string Iso(DateTime value) => Uri.EscapeDataString(value.ToString("O"));

    private async Task<JsonObject> GetJsonAsync(string url)
    {
        var response = await Client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonObject>())!;
    }
}
