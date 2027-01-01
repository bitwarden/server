using System.Security.Cryptography;
using Bit.Core.AdminConsole.Enums.Provider;
using Bit.Core.Billing.Enums;
using Bit.Core.Enums;
using Bit.Infrastructure.EntityFramework.AdminConsole.Models;
using Bit.Infrastructure.EntityFramework.Billing.Models;
using Bit.Seeder.Factories;
using Bit.Seeder.Options;
using Bit.Seeder.Scenes;
using Bit.SeederApi.IntegrationTest.Fixtures.Hosts;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Recipes;

public class ProviderRecipeTests(
    SeederApiApplicationFactory factory,
    SelfHostedSeederApiApplicationFactory selfHostedFactory)
    : IClassFixture<SeederApiApplicationFactory>, IClassFixture<SelfHostedSeederApiApplicationFactory>
{
    [Fact]
    public async Task SeedAsync_WritesBillableProviderWithConfirmedAdminAndPlans()
    {
        var result = await factory.SeedProviderAsync(UniqueOptions());

        var provider = await factory.Data.ReadAsync(db => db.Providers.SingleAsync(p => p.Id == result.ProviderId));
        Assert.Equal((ProviderType.Msp, ProviderStatusType.Billable), (provider.Type, provider.Status));

        var member = Assert.Single(result.Members);
        var admin = await factory.Data.ReadAsync(db => db.Users.SingleAsync(u => u.Email == member.Email));
        var providerUser = await factory.Data.ReadAsync(db =>
            db.ProviderUsers.SingleAsync(pu => pu.ProviderId == result.ProviderId));
        Assert.Equal(admin.Id, providerUser.UserId);
        Assert.Equal(
            (ProviderUserType.ProviderAdmin, ProviderUserStatusType.Confirmed),
            (providerUser.Type, providerUser.Status));

        var plans = await ReadPlansAsync(result.ProviderId);
        Assert.Equal(
            [(PlanType.TeamsMonthly, 25, 0), (PlanType.EnterpriseMonthly, 40, 0)],
            plans.Select(pp => (pp.PlanType, pp.SeatMinimum, pp.AllocatedSeats)));
    }

    [Fact]
    public async Task SeedAsync_WithServiceUsersAndExtraAdmins_ConfirmsEachMemberInItsRole()
    {
        var options = UniqueOptions() with { ServiceUsers = 3, ExtraAdmins = 1 };

        var result = await factory.SeedProviderAsync(options);

        var members = await factory.Data.ReadAsync(db =>
            db.ProviderUsers.Where(pu => pu.ProviderId == result.ProviderId)
                .Join(db.Users, pu => pu.UserId, u => u.Id, (pu, u) => new { u.Email, pu.Type, pu.Status })
                .ToListAsync());
        Assert.Equal(
            [
                ($"admin1@{options.Domain}", ProviderUserType.ProviderAdmin, ProviderUserStatusType.Confirmed),
                ($"admin@{options.Domain}", ProviderUserType.ProviderAdmin, ProviderUserStatusType.Confirmed),
                ($"service-user1@{options.Domain}", ProviderUserType.ServiceUser, ProviderUserStatusType.Confirmed),
                ($"service-user2@{options.Domain}", ProviderUserType.ServiceUser, ProviderUserStatusType.Confirmed),
                ($"service-user3@{options.Domain}", ProviderUserType.ServiceUser, ProviderUserStatusType.Confirmed)
            ],
            members.OrderBy(m => m.Email, StringComparer.Ordinal).Select(m => (m.Email, m.Type, m.Status)));
    }

    [Fact]
    public async Task SeedAsync_ServiceUserEmailExists_ThrowsWithoutWritingAdminOrProvider()
    {
        var options = UniqueOptions() with { ServiceUsers = 1 };
        await factory.PostSceneAsync(Guid.NewGuid().ToString(), nameof(SingleUserScene), new SingleUserScene.Request
        {
            Email = $"service-user1@{options.Domain}",
            Password = "asdfasdfasdf"
        });

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => factory.SeedProviderAsync(options));

        Assert.Contains("--mangle", ex.Message);
        Assert.False(await factory.Data.ReadAsync(db => db.Users.AnyAsync(u => u.Email == $"admin@{options.Domain}")));
        Assert.False(await factory.Data.ReadAsync(db => db.Providers.AnyAsync(p => p.Name == options.Name)));
    }

    [Fact]
    public async Task SeedAsync_SelfHosted_ThrowsWithoutWritingUserOrProvider()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => selfHostedFactory.SeedProviderAsync(UniqueOptions()));

        Assert.StartsWith("Providers cannot exist on a self-hosted instance", ex.Message);
        Assert.False(await selfHostedFactory.Data.ReadAsync(db => db.Users.AnyAsync()));
        Assert.False(await selfHostedFactory.Data.ReadAsync(db => db.Providers.AnyAsync()));
    }

    [Fact]
    public async Task SeedAsync_WithClients_LinksManagedOrganizationsOnAlternatingPlans()
    {
        var result = await factory.SeedProviderAsync(UniqueOptions() with { Clients = 2 });

        var provider = await factory.Data.ReadAsync(db => db.Providers.SingleAsync(p => p.Id == result.ProviderId));
        var organizations = await ReadClientsAsync(result.ProviderId);
        Assert.Equal(
            [
                (PlanType.TeamsMonthly, OrganizationStatusType.Managed, 6, null, provider.BillingEmail),
                (PlanType.EnterpriseMonthly, OrganizationStatusType.Managed, 6, null, provider.BillingEmail)
            ],
            organizations.Select(o => (o.PlanType, o.Status, o.Seats, o.GatewaySubscriptionId, o.BillingEmail)));
    }

    [Fact]
    public async Task SeedAsync_WithClients_ReturnsProviderKeyThatUnwrapsEachReturnedClientKey()
    {
        var result = await factory.SeedProviderAsync(UniqueOptions() with { Clients = 2 });

        var keys = result.Credentials.Provider;
        Assert.NotNull(keys);
        Assert.NotNull(keys.ProviderKeyB64);
        var wrappedKeys = await factory.Data.ReadAsync(db =>
            db.ProviderOrganizations.Where(po => po.ProviderId == result.ProviderId)
                .ToDictionaryAsync(po => po.OrganizationId, po => po.Key));
        Assert.Equal(2, wrappedKeys.Count);
        Assert.Equal(
            wrappedKeys.ToDictionary(link => link.Key, link => Unwrap(link.Value, keys.ProviderKeyB64)),
            keys.Clients.ToDictionary(c => c.OrganizationId, c => c.OrganizationKeyB64));
    }

    [Fact]
    public async Task SeedAsync_WithClient_ReturnsCredentialsForEverySeededUser()
    {
        var options = UniqueOptions() with { Clients = 1 };

        var result = await factory.SeedProviderAsync(options);

        var emails = await factory.Data.ReadAsync(db =>
            db.Users.Where(u => u.Email.EndsWith(options.Domain)).Select(u => u.Email).ToListAsync());
        Assert.Equal(
            emails.Order(StringComparer.Ordinal),
            result.Credentials.Users.Select(u => u.Email).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task SeedAsync_WithClients_AllocatesSummedClientSeatsPerPlan()
    {
        var result = await factory.SeedProviderAsync(UniqueOptions() with { Clients = 3 });

        var plans = await ReadPlansAsync(result.ProviderId);
        Assert.Equal(
            [(PlanType.TeamsMonthly, 12), (PlanType.EnterpriseMonthly, 6)],
            plans.Select(pp => (pp.PlanType, pp.AllocatedSeats)));
    }

    [Fact]
    public async Task SeedAsync_BusinessUnitWithClients_ManagesEveryClientOnItsOnlyPlan()
    {
        var result = await factory.SeedProviderAsync(
            UniqueOptions() with { Type = ProviderType.BusinessUnit, Clients = 2 });

        var provider = await factory.Data.ReadAsync(db => db.Providers.SingleAsync(p => p.Id == result.ProviderId));
        Assert.Equal((ProviderType.BusinessUnit, ProviderStatusType.Billable), (provider.Type, provider.Status));

        var plans = await ReadPlansAsync(result.ProviderId);
        Assert.Equal(
            [(PlanType.EnterpriseMonthly, 40, 12)],
            plans.Select(pp => (pp.PlanType, pp.SeatMinimum, pp.AllocatedSeats)));

        var organizations = await ReadClientsAsync(result.ProviderId);
        Assert.Equal(
            [
                (PlanType.EnterpriseMonthly, OrganizationStatusType.Managed),
                (PlanType.EnterpriseMonthly, OrganizationStatusType.Managed)
            ],
            organizations.Select(o => (o.PlanType, o.Status)));
    }

    [Fact]
    public async Task SeedAsync_Reseller_WritesCreatedProviderWithoutBillingOrAdmin()
    {
        var result = await factory.SeedProviderAsync(UniqueOptions() with { Type = ProviderType.Reseller });

        var provider = await factory.Data.ReadAsync(db => db.Providers.SingleAsync(p => p.Id == result.ProviderId));
        Assert.Equal((ProviderType.Reseller, ProviderStatusType.Created), (provider.Type, provider.Status));
        Assert.Empty(await ReadPlansAsync(result.ProviderId));
        Assert.False(await factory.Data.ReadAsync(db =>
            db.ProviderUsers.AnyAsync(pu => pu.ProviderId == result.ProviderId)));
        Assert.Empty(result.Members);
    }

    [Fact]
    public async Task SeedAsync_ResellerWithClients_LinksUnchangedOrganizationsWithoutKey()
    {
        var options = UniqueOptions() with { Type = ProviderType.Reseller, Clients = 2 };

        var result = await factory.SeedProviderAsync(options);

        var linkKeys = await factory.Data.ReadAsync(db =>
            db.ProviderOrganizations.Where(po => po.ProviderId == result.ProviderId).Select(po => po.Key).ToListAsync());
        Assert.Equal([null, null], linkKeys);

        var organizations = await ReadClientsAsync(result.ProviderId);
        Assert.Equal(
            [
                (PlanType.EnterpriseAnnually, OrganizationStatusType.Created, BillingEmailSeeder.DeriveBillingEmail($"client1.{options.Domain}")),
                (PlanType.EnterpriseAnnually, OrganizationStatusType.Created, BillingEmailSeeder.DeriveBillingEmail($"client2.{options.Domain}"))
            ],
            organizations.Select(o => (o.PlanType, o.Status, o.BillingEmail)));
    }

    [Fact]
    public async Task SeedAsync_ClientOwnerEmailExists_ThrowsWithoutWritingAdminProviderOrOrganization()
    {
        var options = UniqueOptions() with { Clients = 1 };
        var clientDomain = $"client1.{options.Domain}";
        await factory.PostSceneAsync(Guid.NewGuid().ToString(), nameof(SingleUserScene), new SingleUserScene.Request
        {
            Email = $"owner@{clientDomain}",
            Password = "asdfasdfasdf"
        });

        await Assert.ThrowsAsync<InvalidOperationException>(() => factory.SeedProviderAsync(options));

        Assert.False(await factory.Data.ReadAsync(db => db.Users.AnyAsync(u => u.Email == $"admin@{options.Domain}")));
        Assert.False(await factory.Data.ReadAsync(db => db.Providers.AnyAsync(p => p.Name == options.Name)));
        Assert.False(await factory.Data.ReadAsync(db => db.Organizations.AnyAsync(o => o.Identifier == clientDomain)));
    }

    private Task<List<ProviderPlan>> ReadPlansAsync(Guid providerId) =>
        factory.Data.ReadAsync(db =>
            db.ProviderPlans.Where(pp => pp.ProviderId == providerId).OrderBy(pp => pp.PlanType).ToListAsync());

    private async Task<List<Organization>> ReadClientsAsync(Guid providerId)
    {
        var linkedIds = await factory.Data.ReadAsync(db =>
            db.ProviderOrganizations.Where(po => po.ProviderId == providerId)
                .Select(po => po.OrganizationId).ToListAsync());
        return await factory.Data.ReadAsync(db =>
            db.Organizations.Where(o => linkedIds.Contains(o.Id)).OrderBy(o => o.Name).ToListAsync());
    }

    /// <summary>
    /// Decrypts an AES256-CBC-HMAC-SHA256 string ("2.iv|data|mac") that wraps a symmetric key. The first half of the
    /// wrapping key is its encryption key.
    /// </summary>
    private static string Unwrap(string wrappedKey, string wrappingKeyB64)
    {
        var parts = wrappedKey["2.".Length..].Split('|');
        using var aes = Aes.Create();
        aes.Key = Convert.FromBase64String(wrappingKeyB64)[..32];
        return Convert.ToBase64String(
            aes.DecryptCbc(Convert.FromBase64String(parts[1]), Convert.FromBase64String(parts[0])));
    }

    private static ProviderOptions UniqueOptions()
    {
        var id = Guid.NewGuid().ToString("N");
        return new ProviderOptions
        {
            Name = $"MSP {id}",
            Domain = $"msp-{id}.example",
            Type = ProviderType.Msp,
            TeamsSeatMinimum = 25,
            EnterpriseSeatMinimum = 40
        };
    }
}
