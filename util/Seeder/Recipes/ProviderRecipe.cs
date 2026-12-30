using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Providers.Repositories;
using Bit.Core.Entities;
using Bit.Core.Repositories;
using Bit.Core.Settings;
using Bit.RustSDK;
using Bit.Seeder.Extensions;
using Bit.Seeder.Factories;
using Bit.Seeder.Models;
using Bit.Seeder.Options;
using Bit.Seeder.Services;
using Microsoft.AspNetCore.Identity;

namespace Bit.Seeder.Recipes;

/// <summary>
/// Seeds a Managed Service Provider that has completed setup, with a confirmed Provider Admin.
/// </summary>
/// <remarks>
/// Saves through the repositories, and each save commits separately. A database failure partway through can leave an
/// admin with no provider.
/// </remarks>
public class ProviderRecipe(
    IUserRepository userRepository,
    IProviderRepository providerRepository,
    IProviderUserRepository providerUserRepository,
    IProviderPlanRepository providerPlanRepository,
    IPasswordHasher<User> passwordHasher,
    IGlobalSettings globalSettings,
    IManglerService manglerService)
{
    /// <summary>
    /// Seeds the provider, its admin, and its Teams (Monthly) and Enterprise (Monthly) plans. Makes no Stripe calls.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The instance is self-hosted, or a user already has the admin's email. Nothing is written in either case.
    /// </exception>
    public async Task<ProviderSeedResult> SeedAsync(ProviderOptions options)
    {
        globalSettings.ThrowIfSelfHosted("Providers");

        var password = options.Password ?? UserSeeder.DefaultPassword;
        var (admin, _) = UserSeeder.Create(
            new UserSeed { Email = $"admin@{options.Domain}", Password = password },
            passwordHasher,
            manglerService);

        if (await userRepository.GetByEmailAsync(admin.Email) is not null)
        {
            throw new InvalidOperationException(
                "A User with the admin's email already exists in the database, so no rows were inserted. " +
                "Use another --domain, or add --mangle to make every run unique.");
        }

        var provider = ProviderSeeder.Create(
            new ProviderSeed { Name = options.Name, Domain = options.Domain, UseEvents = true },
            manglerService);
        var teamsPlan = ProviderPlanSeeder.Create(
            provider, PlanType.TeamsMonthly, options.TeamsSeatMinimum, allocatedSeats: 0);
        var enterprisePlan = ProviderPlanSeeder.Create(
            provider, PlanType.EnterpriseMonthly, options.EnterpriseSeatMinimum, allocatedSeats: 0);
        var providerKey = RustSdkService.GenerateOrganizationKeys().Key;

        // Saving a User replaces its ID, so the membership has to be built after this line.
        await userRepository.CreateAsync(admin);
        var providerUser = ProviderUserSeeder.CreateConfirmedAdmin(provider, admin, providerKey);

        await providerRepository.CreateAsync(provider);
        await providerUserRepository.CreateAsync(providerUser);
        await providerPlanRepository.CreateAsync(teamsPlan);
        await providerPlanRepository.CreateAsync(enterprisePlan);

        return new ProviderSeedResult(provider.Id, admin.Email, password);
    }
}
