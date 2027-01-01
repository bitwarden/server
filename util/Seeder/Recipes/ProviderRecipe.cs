using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Providers.Repositories;
using Bit.Core.Repositories;
using Bit.Core.Settings;
using Bit.RustSDK;
using Bit.Seeder.Extensions;
using Bit.Seeder.Factories;
using Bit.Seeder.Models;
using Bit.Seeder.Options;

namespace Bit.Seeder.Recipes;

/// <summary>
/// Seeds a Managed Service Provider that has completed setup, with a confirmed Provider Admin and optional clients.
/// </summary>
/// <remarks>
/// Each client organization and each repository save commits separately. A failure partway through can leave client
/// organizations or an admin with no provider.
/// </remarks>
public class ProviderRecipe(
    SeederDependencies deps,
    IUserRepository userRepository,
    IOrganizationRepository organizationRepository,
    IProviderRepository providerRepository,
    IProviderUserRepository providerUserRepository,
    IProviderOrganizationRepository providerOrganizationRepository,
    IProviderPlanRepository providerPlanRepository,
    IGlobalSettings globalSettings)
{
    private const int _usersPerClient = 5;
    private const int _ciphersPerClient = 10;

    /// <summary>
    /// Seeds the provider, its admin, its Teams (Monthly) and Enterprise (Monthly) plans, and its clients, which
    /// alternate between those plans starting with Teams. Makes no Stripe calls.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The instance is self-hosted, or a user already has the email of the admin or of a member of the first client.
    /// Nothing is written in any of these cases.
    /// </exception>
    public async Task<ProviderSeedResult> SeedAsync(ProviderOptions options)
    {
        globalSettings.ThrowIfSelfHosted("Providers");

        var password = options.Password ?? UserSeeder.DefaultPassword;
        var (admin, _) = UserSeeder.Create(
            new UserSeed { Email = $"admin@{options.Domain}", Password = password },
            deps.PasswordHasher,
            deps.ManglerService);

        if (await userRepository.GetByEmailAsync(admin.Email) is not null)
        {
            throw new InvalidOperationException(
                "A User with the admin's email already exists in the database, so no rows were inserted. " +
                "Use another --domain, or add --mangle to make every run unique.");
        }

        // Clients come first so that a collision on the first one leaves the database unchanged.
        var clients = await SeedClientsAsync(options, password);

        var provider = ProviderSeeder.Create(
            new ProviderSeed { Name = options.Name, Domain = options.Domain, UseEvents = true },
            deps.ManglerService);
        var teamsPlan = ProviderPlanSeeder.Create(
            provider, PlanType.TeamsMonthly, options.TeamsSeatMinimum, SumSeats(clients, PlanType.TeamsMonthly));
        var enterprisePlan = ProviderPlanSeeder.Create(
            provider, PlanType.EnterpriseMonthly, options.EnterpriseSeatMinimum, SumSeats(clients, PlanType.EnterpriseMonthly));
        var providerKey = RustSdkService.GenerateOrganizationKeys().Key;

        // Saving a User replaces its ID, so the membership has to be built after this line.
        await userRepository.CreateAsync(admin);
        var providerUser = ProviderUserSeeder.CreateConfirmedAdmin(provider, admin, providerKey);

        await providerRepository.CreateAsync(provider);
        await providerUserRepository.CreateAsync(providerUser);
        await providerPlanRepository.CreateAsync(teamsPlan);
        await providerPlanRepository.CreateAsync(enterprisePlan);

        foreach (var client in clients)
        {
            client.Organization.ConvertToManagedClient(provider, client.Organization.PlanType);
            await organizationRepository.ReplaceAsync(client.Organization);
            await providerOrganizationRepository.CreateAsync(
                ProviderOrganizationSeeder.Create(provider, client.Organization, client.OrganizationKey, providerKey));
        }

        return new ProviderSeedResult(
            provider.Id,
            admin.Email,
            password,
            [.. clients.Select(c => new ProviderClientSeedResult(c.Organization.Id, c.OwnerEmail))]);
    }

    private async Task<List<SeededClient>> SeedClientsAsync(ProviderOptions options, string password)
    {
        var organizationRecipe = new OrganizationRecipe(deps);
        var clients = new List<SeededClient>();

        for (var number = 1; number <= options.Clients; number++)
        {
            var seeded = await organizationRecipe.SeedAsync(new OrganizationVaultOptions
            {
                Name = $"Client {number}",
                Domain = $"client{number}.{options.Domain}",
                Users = _usersPerClient,
                Ciphers = _ciphersPerClient,
                PlanType = number % 2 == 1 ? PlanType.TeamsMonthly : PlanType.EnterpriseMonthly,
                Password = password
            });
            var organization = await organizationRepository.GetByIdAsync(seeded.OrganizationId)
                ?? throw new InvalidOperationException($"Organization {seeded.OrganizationId} not found.");
            var organizationKey = seeded.Credentials.OrganizationKeyB64
                ?? throw new InvalidOperationException($"Organization {seeded.OrganizationId} has no key.");

            clients.Add(new SeededClient(organization, organizationKey, seeded.OwnerEmail));
        }

        return clients;
    }

    private static int SumSeats(List<SeededClient> clients, PlanType planType) =>
        clients.Where(c => c.Organization.PlanType == planType).Sum(c => c.Organization.Seats ?? 0);

    private sealed record SeededClient(Organization Organization, string OrganizationKey, string? OwnerEmail);
}
