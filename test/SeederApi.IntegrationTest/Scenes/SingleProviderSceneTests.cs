using System.Net;
using System.Text.Json;
using Bit.Core.AdminConsole.Enums.Provider;
using Bit.Core.Billing.Enums;
using Bit.Core.Enums;
using Bit.Infrastructure.EntityFramework.AdminConsole.Models;
using Bit.Infrastructure.EntityFramework.Billing.Models;
using Bit.Infrastructure.EntityFramework.Providers.Models;
using Bit.Seeder.Options;
using Bit.Seeder.Scenes;
using Bit.SeederApi.IntegrationTest.Fixtures.Hosts;
using Bit.SeederApi.Models.Request;
using Bit.SeederApi.Models.Response;
using Bit.Test.Common.Helpers;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Scenes;

/// <summary>
/// Exercises the composable SingleProviderScene end-to-end through POST /seed, matching the Provider-Scenes
/// postman collection: seed a provider-admin user, a SEPARATE org-owner user, a client organization owned by
/// the org owner, then a provider that links the admin (as a confirmed ProviderAdmin) and the client org,
/// then cleanup via DELETE /seed/{playId} (providers are torn down first).
/// </summary>
public class SingleProviderSceneTests : IClassFixture<InPlaySeederApiApplicationFactory>, IAsyncLifetime
{
    private readonly HttpClient _client;
    private readonly InPlaySeederApiApplicationFactory _factory;

    public SingleProviderSceneTests(InPlaySeederApiApplicationFactory factory)
    {
        _factory = factory;
        _client = _factory.CreateAuthenticatedClient();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        _client.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task SingleProviderScene_LinksExistingOwnerAndClientOrg_ThenCleansUp()
    {
        var playId = Guid.NewGuid().ToString();

        var providerAdminUserId = await SeedUserAsync(playId);
        var orgOwnerUserId = await SeedUserAsync(playId);
        Assert.NotEqual(providerAdminUserId, orgOwnerUserId);

        var (organizationId, organizationKeyB64) = await SeedClientOrganizationAsync(playId, orgOwnerUserId);

        var providerResult = await PostSceneAsync(playId, nameof(SingleProviderScene), new SingleProviderScene.Request
        {
            OwnerUserId = providerAdminUserId,
            Name = "Acme MSP",
            Type = ProviderType.Msp,
            Plans =
            [
                new SingleProviderScene.PlanConfig { PlanType = PlanType.TeamsMonthly, Seats = 5 },
                new SingleProviderScene.PlanConfig { PlanType = PlanType.EnterpriseMonthly, Seats = 10 }
            ],
            Organizations =
            [
                new SingleProviderScene.OrganizationLink
                {
                    OrganizationId = organizationId,
                    OrganizationKeyB64 = organizationKeyB64
                }
            ],
            GatewayCustomerId = "cus_test123",
            GatewaySubscriptionId = "sub_test123"
        });

        var providerId = providerResult.GetProperty("providerId").GetGuid();
        Assert.False(string.IsNullOrEmpty(providerResult.GetProperty("providerKeyB64").GetString()));
        Assert.Single(providerResult.GetProperty("providerOrganizationIds").EnumerateArray());
        Assert.NotEqual(Guid.Empty, providerResult.GetProperty("providerUserId").GetGuid());

        var provider = await GetProviderAsync(providerId);
        Assert.Equal(ProviderType.Msp, provider.Type);
        Assert.Equal(ProviderStatusType.Billable, provider.Status);
        Assert.True(provider.Enabled);
        Assert.True(provider.UseEvents);
        Assert.Equal(GatewayType.Stripe, provider.Gateway);
        Assert.Equal("cus_test123", provider.GatewayCustomerId);
        Assert.Equal("sub_test123", provider.GatewaySubscriptionId);

        var admin = await _factory.Data.ReadAsync(db =>
            db.ProviderUsers.SingleAsync(pu =>
                pu.ProviderId == providerId && pu.Type == ProviderUserType.ProviderAdmin));
        Assert.Equal(providerAdminUserId, admin.UserId);
        Assert.Equal(ProviderUserStatusType.Confirmed, admin.Status);
        Assert.False(string.IsNullOrEmpty(admin.Key));

        var orgLink = await _factory.Data.ReadAsync(db =>
            db.ProviderOrganizations.SingleAsync(po => po.ProviderId == providerId));
        Assert.Equal(organizationId, orgLink.OrganizationId);
        // The organization key is wrapped under the provider key as a type-2 EncString (not the base64
        // text), so a client can unwrap it back into the organization key via unwrap_symmetric_key.
        Assert.StartsWith("2.", orgLink.Key);

        var plans = await GetProviderPlansAsync(providerId);
        Assert.Equal(2, plans.Count);
        Assert.Contains(plans, pp => pp.PlanType == PlanType.TeamsMonthly);
        Assert.Contains(plans, pp => pp.PlanType == PlanType.EnterpriseMonthly);
        Assert.All(plans, pp => Assert.True(pp.IsConfigured()));

        var deleteResponse = await _client.DeleteAsync($"/seed/{playId}");
        await Assert.SuccessResponseAsync(deleteResponse);

        // Providers (and their cascading users/orgs/plans links) are deleted first, then the linked
        // owner/org-owner users and the client organization tracked under the same play.
        Assert.False(await _factory.Data.ReadAsync(db => db.Providers.AnyAsync(p => p.Id == providerId)));
        Assert.False(await _factory.Data.ReadAsync(db => db.ProviderUsers.AnyAsync(pu => pu.ProviderId == providerId)));
        Assert.False(await ProviderHasOrganizationsAsync(providerId));
        Assert.False(await _factory.Data.ReadAsync(db => db.ProviderPlans.AnyAsync(pp => pp.ProviderId == providerId)));

        Assert.False(await _factory.Data.ReadAsync(db =>
            db.Users.AnyAsync(u => u.Id == providerAdminUserId || u.Id == orgOwnerUserId)));
        Assert.False(await _factory.Data.ReadAsync(db => db.Organizations.AnyAsync(o => o.Id == organizationId)));
    }

    [Theory]
    [InlineData(ProviderType.Msp, ProviderStatusType.Pending)]
    [InlineData(ProviderType.BusinessUnit, ProviderStatusType.Pending)]
    [InlineData(ProviderType.Reseller, ProviderStatusType.Created)]
    public async Task SingleProviderScene_PassesProviderStatusThrough(ProviderType type, ProviderStatusType status)
    {
        var playId = Guid.NewGuid().ToString();

        var providerAdminUserId = await SeedUserAsync(playId);

        var providerResult = await PostSceneAsync(playId, nameof(SingleProviderScene), new SingleProviderScene.Request
        {
            OwnerUserId = providerAdminUserId,
            Name = $"Status {type}",
            Type = type,
            Status = status
        });
        var providerId = providerResult.GetProperty("providerId").GetGuid();

        var provider = await GetProviderAsync(providerId);
        Assert.Equal(type, provider.Type);
        Assert.Equal(status, provider.Status);
    }

    [Theory]
    [InlineData(ProviderType.Msp, ProviderStatusType.Created)]
    [InlineData(ProviderType.BusinessUnit, ProviderStatusType.Created)]
    [InlineData(ProviderType.Reseller, ProviderStatusType.Billable)]
    [InlineData(ProviderType.Reseller, ProviderStatusType.Pending)]
    public async Task SingleProviderScene_InvalidTypeStatusPair_ReturnsBadRequestWithoutWrites(
        ProviderType type, ProviderStatusType status)
    {
        var playId = Guid.NewGuid().ToString();
        var providerName = $"Invalid {type} {status} {Guid.NewGuid():N}";

        var providerAdminUserId = await SeedUserAsync(playId);
        var orgOwnerUserId = await SeedUserAsync(playId);
        var (organizationId, organizationKeyB64) = await SeedClientOrganizationAsync(playId, orgOwnerUserId);

        var response = await _client.PostAsJsonAsync("/seed", new SeedRequestModel
        {
            Template = nameof(SingleProviderScene),
            Arguments = JsonSerializer.SerializeToElement(new SingleProviderScene.Request
            {
                OwnerUserId = providerAdminUserId,
                Name = providerName,
                Type = type,
                Status = status,
                Plans = [new SingleProviderScene.PlanConfig { PlanType = PlanType.EnterpriseMonthly, Seats = 5 }],
                Organizations = [Link(organizationId, organizationKeyB64)]
            })
        }, playId);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        Assert.False(await ProviderExistsWithNameEndingWithAsync(providerName));
        Assert.False(await UserIsProviderUserAsync(providerAdminUserId));
        Assert.False(await OrganizationHasProviderAsync(organizationId));
        var organization = await GetOrganizationAsync(organizationId);
        Assert.Equal(OrganizationStatusType.Created, organization.Status);
        Assert.Equal(PlanType.EnterpriseAnnually, organization.PlanType);
    }

    [Theory]
    [InlineData("cus_pending", null)]
    [InlineData(null, "sub_pending")]
    public async Task SingleProviderScene_PendingProviderWithGatewayIds_ReturnsBadRequestWithoutWrites(
        string? gatewayCustomerId, string? gatewaySubscriptionId)
    {
        var playId = Guid.NewGuid().ToString();
        var providerName = $"Pending Gateway {Guid.NewGuid():N}";

        var providerAdminUserId = await SeedUserAsync(playId);

        var response = await _client.PostAsJsonAsync("/seed", new SeedRequestModel
        {
            Template = nameof(SingleProviderScene),
            Arguments = JsonSerializer.SerializeToElement(new SingleProviderScene.Request
            {
                OwnerUserId = providerAdminUserId,
                Name = providerName,
                Type = ProviderType.Msp,
                Status = ProviderStatusType.Pending,
                GatewayCustomerId = gatewayCustomerId,
                GatewaySubscriptionId = gatewaySubscriptionId
            })
        }, playId);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        Assert.False(await ProviderExistsWithNameEndingWithAsync(providerName));
        Assert.False(await UserIsProviderUserAsync(providerAdminUserId));
    }

    [Theory]
    [InlineData(ProviderType.Msp)]
    [InlineData(ProviderType.BusinessUnit)]
    public async Task SingleProviderScene_PendingProviderLinksOrgWithoutConverting(ProviderType type)
    {
        var playId = Guid.NewGuid().ToString();

        var providerAdminUserId = await SeedUserAsync(playId);
        var orgOwnerUserId = await SeedUserAsync(playId);
        var (organizationId, organizationKeyB64) = await SeedClientOrganizationAsync(
            playId,
            orgOwnerUserId,
            gatewayCustomerId: "cus_seed",
            gatewaySubscriptionId: "sub_seed");

        var providerResult = await PostSceneAsync(playId, nameof(SingleProviderScene), new SingleProviderScene.Request
        {
            OwnerUserId = providerAdminUserId,
            Name = $"Pending {type}",
            Type = type,
            Status = ProviderStatusType.Pending,
            Plans = [new SingleProviderScene.PlanConfig { PlanType = PlanType.EnterpriseMonthly, Seats = 5 }],
            Organizations = [Link(organizationId, organizationKeyB64)]
        });
        var providerId = providerResult.GetProperty("providerId").GetGuid();

        Assert.True(await _factory.Data.ReadAsync(db =>
            db.ProviderOrganizations.AnyAsync(po =>
                po.ProviderId == providerId && po.OrganizationId == organizationId)));

        var organization = await GetOrganizationAsync(organizationId);
        Assert.Equal(OrganizationStatusType.Created, organization.Status);
        Assert.Equal(PlanType.EnterpriseAnnually, organization.PlanType);
        Assert.Equal("sub_seed", organization.GatewaySubscriptionId);

        var plan = await GetProviderPlanAsync(providerId);
        Assert.Equal(0, plan.AllocatedSeats);
    }

    [Fact]
    public async Task SingleProviderScene_ConvertsLinkedOrgsToManagedClients()
    {
        var playId = Guid.NewGuid().ToString();

        var providerAdminUserId = await SeedUserAsync(playId);
        var orgOwnerUserId = await SeedUserAsync(playId);
        var (organizationId, organizationKeyB64) = await SeedClientOrganizationAsync(
            playId,
            orgOwnerUserId,
            gatewayCustomerId: "cus_seed",
            gatewaySubscriptionId: "sub_seed",
            overrides: new OrganizationOverrides { SyncSeats = false },
            enableSecretsManager: true,
            smSeats: 4);

        var providerResult = await PostSceneAsync(playId, nameof(SingleProviderScene), new SingleProviderScene.Request
        {
            OwnerUserId = providerAdminUserId,
            Name = "Managed MSP",
            Type = ProviderType.Msp,
            Plans =
            [
                new SingleProviderScene.PlanConfig { PlanType = PlanType.TeamsMonthly, Seats = 5 },
                new SingleProviderScene.PlanConfig { PlanType = PlanType.EnterpriseMonthly, Seats = 10 }
            ],
            Organizations = [Link(organizationId, organizationKeyB64)]
        });
        var providerId = providerResult.GetProperty("providerId").GetGuid();

        var provider = await GetProviderAsync(providerId);
        var organization = await GetOrganizationAsync(organizationId);
        Assert.Equal(OrganizationStatusType.Managed, organization.Status);
        Assert.Equal(PlanType.EnterpriseMonthly, organization.PlanType);
        Assert.Equal("Enterprise (Monthly)", organization.Plan);
        Assert.False(organization.SyncSeats);
        Assert.True(organization.UseSecretsManager);
        Assert.Equal(4, organization.SmSeats);
        Assert.Equal(provider.BillingEmail, organization.BillingEmail);
        Assert.Equal("cus_seed", organization.GatewayCustomerId);
        Assert.Null(organization.GatewaySubscriptionId);
    }

    [Fact]
    public async Task SingleProviderScene_BusinessUnitConvertsTeamsOrgToEnterpriseClient()
    {
        var playId = Guid.NewGuid().ToString();

        var providerAdminUserId = await SeedUserAsync(playId);
        var orgOwnerUserId = await SeedUserAsync(playId);
        var (organizationId, organizationKeyB64) =
            await SeedClientOrganizationAsync(playId, orgOwnerUserId, PlanType.TeamsAnnually, 6);

        var seeded = await GetOrganizationAsync(organizationId);
        Assert.False(seeded.UseSso);
        Assert.False(seeded.UsePolicies);
        Assert.False(seeded.UseResetPassword);
        Assert.False(seeded.UseMyItems);

        var providerResult = await PostSceneAsync(playId, nameof(SingleProviderScene), new SingleProviderScene.Request
        {
            OwnerUserId = providerAdminUserId,
            Name = "Managed Business Unit",
            Type = ProviderType.BusinessUnit,
            Plans = [new SingleProviderScene.PlanConfig { PlanType = PlanType.EnterpriseAnnually, Seats = 2 }],
            Organizations = [Link(organizationId, organizationKeyB64)]
        });
        var providerId = providerResult.GetProperty("providerId").GetGuid();

        var organization = await GetOrganizationAsync(organizationId);
        Assert.Equal(OrganizationStatusType.Managed, organization.Status);
        Assert.Equal(PlanType.EnterpriseAnnually, organization.PlanType);
        Assert.Equal("Enterprise (Annually)", organization.Plan);
        Assert.True(organization.UseSso);
        Assert.True(organization.UsePolicies);
        Assert.True(organization.UseResetPassword);
        Assert.True(organization.UseMyItems);

        var plan = await GetProviderPlanAsync(providerId);
        Assert.Equal(PlanType.EnterpriseAnnually, plan.PlanType);
        Assert.Equal(6, plan.AllocatedSeats);
    }

    [Fact]
    public async Task SingleProviderScene_AllocatesSeatsPerPlanFromLinkedClients()
    {
        var playId = Guid.NewGuid().ToString();

        var providerAdminUserId = await SeedUserAsync(playId);
        var orgOwnerUserId = await SeedUserAsync(playId);
        var teamsAnnual = await SeedClientOrganizationAsync(playId, orgOwnerUserId, PlanType.TeamsAnnually, 3);
        var enterpriseAnnual = await SeedClientOrganizationAsync(playId, orgOwnerUserId, PlanType.EnterpriseAnnually, 7);
        var enterpriseMonthly = await SeedClientOrganizationAsync(playId, orgOwnerUserId, PlanType.EnterpriseMonthly, 4);

        var providerResult = await PostSceneAsync(playId, nameof(SingleProviderScene), new SingleProviderScene.Request
        {
            OwnerUserId = providerAdminUserId,
            Name = "Seat MSP",
            Type = ProviderType.Msp,
            Plans =
            [
                new SingleProviderScene.PlanConfig { PlanType = PlanType.TeamsMonthly, Seats = 20 },
                new SingleProviderScene.PlanConfig { PlanType = PlanType.EnterpriseMonthly, Seats = 5 }
            ],
            Organizations =
            [
                Link(teamsAnnual.OrganizationId, teamsAnnual.OrganizationKeyB64),
                Link(enterpriseAnnual.OrganizationId, enterpriseAnnual.OrganizationKeyB64),
                Link(enterpriseMonthly.OrganizationId, enterpriseMonthly.OrganizationKeyB64)
            ]
        });
        var providerId = providerResult.GetProperty("providerId").GetGuid();

        var plans = await GetProviderPlansAsync(providerId);

        var teams = plans.Single(pp => pp.PlanType == PlanType.TeamsMonthly);
        Assert.Equal(20, teams.SeatMinimum);
        Assert.Equal(3, teams.AllocatedSeats);
        Assert.Equal(0, teams.PurchasedSeats);

        var enterprise = plans.Single(pp => pp.PlanType == PlanType.EnterpriseMonthly);
        Assert.Equal(5, enterprise.SeatMinimum);
        Assert.Equal(11, enterprise.AllocatedSeats);
        Assert.Equal(6, enterprise.PurchasedSeats);
    }

    [Theory]
    [InlineData(ProviderType.Msp)]
    [InlineData(ProviderType.BusinessUnit)]
    public async Task SingleProviderScene_BillableProviderWithoutOrganizations_SeedsUnallocatedPlan(ProviderType type)
    {
        var playId = Guid.NewGuid().ToString();

        var providerAdminUserId = await SeedUserAsync(playId);

        var providerResult = await PostSceneAsync(playId, nameof(SingleProviderScene), new SingleProviderScene.Request
        {
            OwnerUserId = providerAdminUserId,
            Name = $"Empty {type}",
            Type = type,
            Plans = [new SingleProviderScene.PlanConfig { PlanType = PlanType.EnterpriseMonthly, Seats = 10 }]
        });
        var providerId = providerResult.GetProperty("providerId").GetGuid();
        Assert.Empty(providerResult.GetProperty("providerOrganizationIds").EnumerateArray());

        var provider = await GetProviderAsync(providerId);
        Assert.Equal(ProviderStatusType.Billable, provider.Status);
        Assert.False(await ProviderHasOrganizationsAsync(providerId));

        var plan = await GetProviderPlanAsync(providerId);
        Assert.Equal(PlanType.EnterpriseMonthly, plan.PlanType);
        Assert.Equal(10, plan.SeatMinimum);
        Assert.Equal(0, plan.AllocatedSeats);
        Assert.Equal(0, plan.PurchasedSeats);
    }

    [Theory]
    [InlineData(ProviderType.Msp)]
    [InlineData(ProviderType.BusinessUnit)]
    public async Task SingleProviderScene_LinkedOrgWithoutMatchingPlan_ReturnsBadRequestWithoutWrites(ProviderType type)
    {
        var playId = Guid.NewGuid().ToString();
        var providerName = $"Invalid {type} {Guid.NewGuid():N}";

        var providerAdminUserId = await SeedUserAsync(playId);
        var orgOwnerUserId = await SeedUserAsync(playId);
        var (organizationId, organizationKeyB64) = await SeedClientOrganizationAsync(playId, orgOwnerUserId);

        var response = await _client.PostAsJsonAsync("/seed", new SeedRequestModel
        {
            Template = nameof(SingleProviderScene),
            Arguments = JsonSerializer.SerializeToElement(new SingleProviderScene.Request
            {
                OwnerUserId = providerAdminUserId,
                Name = providerName,
                Type = type,
                Plans = [new SingleProviderScene.PlanConfig { PlanType = PlanType.TeamsMonthly, Seats = 5 }],
                Organizations = [Link(organizationId, organizationKeyB64)]
            })
        }, playId);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        Assert.False(await ProviderExistsWithNameEndingWithAsync(providerName));
        Assert.False(await UserIsProviderUserAsync(providerAdminUserId));
        Assert.False(await OrganizationHasProviderAsync(organizationId));
        var organization = await GetOrganizationAsync(organizationId);
        Assert.Equal(OrganizationStatusType.Created, organization.Status);
        Assert.Equal(PlanType.EnterpriseAnnually, organization.PlanType);
    }

    [Fact]
    public async Task SingleProviderScene_MalformedOrganizationKey_ReturnsBadRequestWithoutWrites()
    {
        var playId = Guid.NewGuid().ToString();
        var providerName = $"Bad Key {Guid.NewGuid():N}";

        var providerAdminUserId = await SeedUserAsync(playId);
        var orgOwnerUserId = await SeedUserAsync(playId);
        var valid = await SeedClientOrganizationAsync(playId, orgOwnerUserId);
        var malformed = await SeedClientOrganizationAsync(playId, orgOwnerUserId);

        var response = await _client.PostAsJsonAsync("/seed", new SeedRequestModel
        {
            Template = nameof(SingleProviderScene),
            Arguments = JsonSerializer.SerializeToElement(new SingleProviderScene.Request
            {
                OwnerUserId = providerAdminUserId,
                Name = providerName,
                Type = ProviderType.Msp,
                Plans = [new SingleProviderScene.PlanConfig { PlanType = PlanType.EnterpriseMonthly, Seats = 5 }],
                Organizations =
                [
                    Link(valid.OrganizationId, valid.OrganizationKeyB64),
                    Link(malformed.OrganizationId, "not-a-key")
                ]
            })
        }, playId);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        Assert.False(await ProviderExistsWithNameEndingWithAsync(providerName));
        Assert.False(await UserIsProviderUserAsync(providerAdminUserId));
        Assert.False(await _factory.Data.ReadAsync(db =>
            db.ProviderOrganizations.AnyAsync(po =>
                po.OrganizationId == valid.OrganizationId || po.OrganizationId == malformed.OrganizationId)));
        var organizations = await _factory.Data.ReadAsync(db =>
            db.Organizations
                .Where(o => o.Id == valid.OrganizationId || o.Id == malformed.OrganizationId)
                .ToListAsync());
        Assert.Equal(2, organizations.Count);
        Assert.All(organizations, o =>
        {
            Assert.Equal(OrganizationStatusType.Created, o.Status);
            Assert.Equal(PlanType.EnterpriseAnnually, o.PlanType);
        });
    }

    [Fact]
    public async Task SingleProviderScene_OrganizationAlreadyLinkedToProvider_ReturnsBadRequestWithoutWrites()
    {
        var playId = Guid.NewGuid().ToString();
        var secondProviderName = $"Second Provider {Guid.NewGuid():N}";

        var firstAdminUserId = await SeedUserAsync(playId);
        var secondAdminUserId = await SeedUserAsync(playId);
        var orgOwnerUserId = await SeedUserAsync(playId);
        var (organizationId, organizationKeyB64) = await SeedClientOrganizationAsync(playId, orgOwnerUserId);

        await PostSceneAsync(playId, nameof(SingleProviderScene), new SingleProviderScene.Request
        {
            OwnerUserId = firstAdminUserId,
            Name = "First Provider",
            Type = ProviderType.Msp,
            Status = ProviderStatusType.Pending,
            Organizations = [Link(organizationId, organizationKeyB64)]
        });

        var response = await _factory.PostSceneRequestAsync(playId, nameof(SingleProviderScene), new SingleProviderScene.Request
        {
            OwnerUserId = secondAdminUserId,
            Name = secondProviderName,
            Type = ProviderType.Msp,
            Status = ProviderStatusType.Pending,
            Organizations = [Link(organizationId, organizationKeyB64)]
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("already belongs to a provider", await response.Content.ReadAsStringAsync());

        Assert.False(await ProviderExistsWithNameEndingWithAsync(secondProviderName));
        Assert.False(await UserIsProviderUserAsync(secondAdminUserId));
        Assert.Equal(1, await CountProviderOrganizationsAsync(organizationId));
    }

    [Fact]
    public async Task SingleProviderScene_DuplicateIdenticalOrganizationLinks_LinksOrganizationOnce()
    {
        var playId = Guid.NewGuid().ToString();

        var providerAdminUserId = await SeedUserAsync(playId);
        var orgOwnerUserId = await SeedUserAsync(playId);
        var (organizationId, organizationKeyB64) =
            await SeedClientOrganizationAsync(playId, orgOwnerUserId, seats: 7);

        var providerResult = await PostSceneAsync(playId, nameof(SingleProviderScene), new SingleProviderScene.Request
        {
            OwnerUserId = providerAdminUserId,
            Name = "Duplicate Link MSP",
            Type = ProviderType.Msp,
            Plans = [new SingleProviderScene.PlanConfig { PlanType = PlanType.EnterpriseMonthly, Seats = 5 }],
            Organizations = [Link(organizationId, organizationKeyB64), Link(organizationId, organizationKeyB64)]
        });
        var providerId = providerResult.GetProperty("providerId").GetGuid();
        Assert.Single(providerResult.GetProperty("providerOrganizationIds").EnumerateArray());

        Assert.Equal(1, await CountProviderOrganizationsAsync(organizationId));
        var plan = await GetProviderPlanAsync(providerId);
        Assert.Equal(7, plan.AllocatedSeats);
    }

    [Fact]
    public async Task SingleProviderScene_ConflictingOrganizationKeys_ReturnsBadRequestWithoutWrites()
    {
        var playId = Guid.NewGuid().ToString();
        var providerName = $"Conflicting Keys {Guid.NewGuid():N}";

        var providerAdminUserId = await SeedUserAsync(playId);
        var orgOwnerUserId = await SeedUserAsync(playId);
        var (organizationId, organizationKeyB64) = await SeedClientOrganizationAsync(playId, orgOwnerUserId);
        var (_, otherOrganizationKeyB64) = await SeedClientOrganizationAsync(playId, orgOwnerUserId);

        var response = await _factory.PostSceneRequestAsync(playId, nameof(SingleProviderScene), new SingleProviderScene.Request
        {
            OwnerUserId = providerAdminUserId,
            Name = providerName,
            Type = ProviderType.Msp,
            Plans = [new SingleProviderScene.PlanConfig { PlanType = PlanType.EnterpriseMonthly, Seats = 5 }],
            Organizations =
            [
                Link(organizationId, organizationKeyB64),
                Link(organizationId, otherOrganizationKeyB64)
            ]
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains($"Conflicting organization keys requested for organization {organizationId}.", body);
        Assert.DoesNotContain(organizationKeyB64, body);
        Assert.DoesNotContain(otherOrganizationKeyB64, body);

        Assert.False(await ProviderExistsWithNameEndingWithAsync(providerName));
        Assert.False(await UserIsProviderUserAsync(providerAdminUserId));
        Assert.False(await OrganizationHasProviderAsync(organizationId));
        var organization = await GetOrganizationAsync(organizationId);
        Assert.Equal(OrganizationStatusType.Created, organization.Status);
    }

    [Fact]
    public async Task SingleProviderScene_DuplicateIdenticalPlans_SeedsPlanOnce()
    {
        var playId = Guid.NewGuid().ToString();

        var providerAdminUserId = await SeedUserAsync(playId);

        var providerResult = await PostSceneAsync(playId, nameof(SingleProviderScene), new SingleProviderScene.Request
        {
            OwnerUserId = providerAdminUserId,
            Name = "Duplicate Plan MSP",
            Type = ProviderType.Msp,
            Plans =
            [
                new SingleProviderScene.PlanConfig { PlanType = PlanType.EnterpriseMonthly, Seats = 10 },
                new SingleProviderScene.PlanConfig { PlanType = PlanType.EnterpriseMonthly, Seats = 10 }
            ]
        });
        var providerId = providerResult.GetProperty("providerId").GetGuid();

        var plan = await GetProviderPlanAsync(providerId);
        Assert.Equal(PlanType.EnterpriseMonthly, plan.PlanType);
        Assert.Equal(10, plan.SeatMinimum);
    }

    [Fact]
    public async Task SingleProviderScene_ConflictingPlanSeatMinimums_ReturnsBadRequestWithoutWrites()
    {
        var playId = Guid.NewGuid().ToString();
        var providerName = $"Conflicting Plans {Guid.NewGuid():N}";

        var providerAdminUserId = await SeedUserAsync(playId);
        var orgOwnerUserId = await SeedUserAsync(playId);
        var (organizationId, organizationKeyB64) = await SeedClientOrganizationAsync(playId, orgOwnerUserId);

        var response = await _factory.PostSceneRequestAsync(playId, nameof(SingleProviderScene), new SingleProviderScene.Request
        {
            OwnerUserId = providerAdminUserId,
            Name = providerName,
            Type = ProviderType.Msp,
            Plans =
            [
                new SingleProviderScene.PlanConfig { PlanType = PlanType.EnterpriseMonthly, Seats = 5 },
                new SingleProviderScene.PlanConfig { PlanType = PlanType.EnterpriseMonthly, Seats = 10 }
            ],
            Organizations = [Link(organizationId, organizationKeyB64)]
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(
            $"Conflicting seat minimums requested for plan {PlanType.EnterpriseMonthly}.",
            await response.Content.ReadAsStringAsync());

        Assert.False(await ProviderExistsWithNameEndingWithAsync(providerName));
        Assert.False(await UserIsProviderUserAsync(providerAdminUserId));
        Assert.False(await OrganizationHasProviderAsync(organizationId));
        var organization = await GetOrganizationAsync(organizationId);
        Assert.Equal(OrganizationStatusType.Created, organization.Status);
    }

    [Theory]
    [InlineData(ProviderUserType.ServiceUser, ProviderUserStatusType.Confirmed)]
    [InlineData(ProviderUserType.ProviderAdmin, ProviderUserStatusType.Accepted)]
    [InlineData(ProviderUserType.ServiceUser, ProviderUserStatusType.Invited)]
    public async Task ProviderUserScene_CreatesMemberWithTypeAndStatus(
        ProviderUserType type, ProviderUserStatusType status)
    {
        var playId = Guid.NewGuid().ToString();

        var providerAdminUserId = await SeedUserAsync(playId);
        var memberUserId = await SeedUserAsync(playId);

        var providerResult = await PostSceneAsync(playId, nameof(SingleProviderScene), new SingleProviderScene.Request
        {
            OwnerUserId = providerAdminUserId,
            Name = "Member MSP",
            Type = ProviderType.Msp
        });
        var providerId = providerResult.GetProperty("providerId").GetGuid();

        var memberResult = await PostSceneAsync(playId, nameof(ProviderUserScene), new ProviderUserScene.Request
        {
            UserId = memberUserId,
            ProviderId = providerId,
            ProviderKeyB64 = providerResult.GetProperty("providerKeyB64").GetString()!,
            ProviderUserType = type,
            ProviderUserStatusType = status
        });
        var providerUserId = memberResult.GetProperty("providerUserId").GetGuid();

        var member = await _factory.Data.ReadAsync(db => db.ProviderUsers.SingleAsync(pu => pu.Id == providerUserId));
        Assert.Equal(providerId, member.ProviderId);
        Assert.Equal(type, member.Type);
        Assert.Equal(status, member.Status);

        if (status == ProviderUserStatusType.Invited)
        {
            Assert.Null(member.UserId);
            Assert.False(string.IsNullOrEmpty(member.Email));
        }
        else
        {
            Assert.Equal(memberUserId, member.UserId);
        }

        if (status == ProviderUserStatusType.Confirmed)
        {
            Assert.StartsWith("4.", member.Key);
        }
        else
        {
            Assert.Null(member.Key);
        }

        var deleteResponse = await _client.DeleteAsync($"/seed/{playId}");
        await Assert.SuccessResponseAsync(deleteResponse);

        Assert.False(await _factory.Data.ReadAsync(db => db.ProviderUsers.AnyAsync(pu => pu.Id == providerUserId)));
    }

    private static SingleProviderScene.OrganizationLink Link(Guid organizationId, string organizationKeyB64) =>
        new() { OrganizationId = organizationId, OrganizationKeyB64 = organizationKeyB64 };

    private async Task<Guid> SeedUserAsync(string playId) => (await _factory.SeedUserAsync(playId)).UserId;

    private async Task<(Guid OrganizationId, string OrganizationKeyB64)> SeedClientOrganizationAsync(
        string playId,
        Guid ownerUserId,
        PlanType planType = PlanType.EnterpriseAnnually,
        int seats = 10,
        string? gatewayCustomerId = null,
        string? gatewaySubscriptionId = null,
        OrganizationOverrides? overrides = null,
        bool enableSecretsManager = false,
        int? smSeats = null)
    {
        var result = await PostSceneAsync(playId, "SingleOrganizationScene", new SingleOrganizationScene.Request
        {
            OwnerUserId = ownerUserId,
            PlanType = planType,
            Name = "Provider Client Org",
            Domain = $"client-{Guid.NewGuid():N}.example.com",
            Seats = seats,
            GatewayCustomerId = gatewayCustomerId,
            GatewaySubscriptionId = gatewaySubscriptionId,
            Overrides = overrides,
            EnableSecretsManager = enableSecretsManager,
            SmSeats = smSeats
        });

        return (result.GetProperty("organizationId").GetGuid(),
            result.GetProperty("organizationKeyB64").GetString()!);
    }

    private async Task<JsonElement> PostSceneAsync<TRequest>(string playId, string template, TRequest arguments)
    {
        var response = await _client.PostAsJsonAsync("/seed", new SeedRequestModel
        {
            Template = template,
            Arguments = JsonSerializer.SerializeToElement(arguments)
        }, playId);

        await Assert.SuccessResponseAsync(response);

        var model = await response.Content.ReadFromJsonAsync<SceneResponseModel>();
        Assert.NotNull(model);
        Assert.NotNull(model!.Result);
        return (JsonElement)model.Result!;
    }

    private Task<Provider> GetProviderAsync(Guid providerId) =>
        _factory.Data.ReadAsync(db => db.Providers.SingleAsync(p => p.Id == providerId));

    private Task<List<ProviderPlan>> GetProviderPlansAsync(Guid providerId) =>
        _factory.Data.ReadAsync(db => db.ProviderPlans.Where(pp => pp.ProviderId == providerId).ToListAsync());

    private Task<bool> ProviderHasOrganizationsAsync(Guid providerId) =>
        _factory.Data.ReadAsync(db => db.ProviderOrganizations.AnyAsync(po => po.ProviderId == providerId));

    private Task<bool> ProviderExistsWithNameEndingWithAsync(string providerName) =>
        _factory.Data.ReadAsync(db => db.Providers.AnyAsync(p => p.Name!.EndsWith(providerName)));

    private Task<bool> UserIsProviderUserAsync(Guid userId) =>
        _factory.Data.ReadAsync(db => db.ProviderUsers.AnyAsync(pu => pu.UserId == userId));

    private Task<bool> OrganizationHasProviderAsync(Guid organizationId) =>
        _factory.Data.ReadAsync(db => db.ProviderOrganizations.AnyAsync(po => po.OrganizationId == organizationId));

    private Task<Organization> GetOrganizationAsync(Guid organizationId) =>
        _factory.Data.ReadAsync(db => db.Organizations.SingleAsync(o => o.Id == organizationId));

    private Task<ProviderPlan> GetProviderPlanAsync(Guid providerId) =>
        _factory.Data.ReadAsync(db => db.ProviderPlans.SingleAsync(pp => pp.ProviderId == providerId));

    private Task<int> CountProviderOrganizationsAsync(Guid organizationId) =>
        _factory.Data.ReadAsync(db => db.ProviderOrganizations.CountAsync(po => po.OrganizationId == organizationId));
}
