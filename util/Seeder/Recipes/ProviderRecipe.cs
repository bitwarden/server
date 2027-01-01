using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Enums.Provider;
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
using Bit.Seeder.Pipeline;
using Bit.Seeder.Services;
using Provider = Bit.Core.AdminConsole.Entities.Provider.Provider;

namespace Bit.Seeder.Recipes;

/// <summary>
/// Seeds a Managed Service Provider or a Business Unit that has completed setup, with confirmed members, or a Reseller,
/// which has no members. Each can have clients.
/// </summary>
/// <remarks>
/// Each client organization and each repository save commits separately. A failure partway through can leave client
/// organizations with no provider, or a provider with only some of its members, plans and clients.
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
    /// Seeds a provider from an embedded preset.
    /// </summary>
    /// <param name="presetName">Name of the embedded preset (e.g., "provider.msp")</param>
    /// <param name="password">Optional password for all seeded accounts</param>
    /// <param name="kdfIterations">Optional KDF iteration count override</param>
    /// <param name="providerName">Optional provider name override</param>
    /// <param name="adminEmail">Optional admin email override. Replaces the default <c>admin@&lt;domain&gt;</c> when provided.</param>
    /// <exception cref="InvalidOperationException">
    /// The preset is not a valid provider preset, the instance is self-hosted, or a user already has the email of a
    /// provider member or of a member of the first client. Nothing is written in any of these cases.
    /// </exception>
    public async Task<ProviderSeedResult> SeedAsync(
        string presetName,
        string? password = null,
        int? kdfIterations = null,
        string? providerName = null,
        string? adminEmail = null)
    {
        var reader = new SeedReader();
        var preset = reader.Read<SeedPreset>($"presets.{presetName}");
        PresetValidator.Validate(preset, presetName, reader);

        if (preset.Provider is not { } provider)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' is not a provider preset. Use OrganizationRecipe or IndividualUserRecipe instead.");
        }

        return await SeedAsync(new ProviderOptions
        {
            Name = string.IsNullOrWhiteSpace(providerName) ? provider.Name : providerName,
            Domain = provider.Domain,
            Type = ProviderTypeParser.Parse(provider.Type),
            Clients = provider.Clients,
            AdminEmail = adminEmail,
            KdfIterations = kdfIterations ?? preset.KdfIterations ?? UserSeed.DefaultKdfIterations,
            Password = password
        });
    }

    /// <summary>
    /// Seeds the provider and its clients, plus members and plans for every type except Reseller. An MSP has a Teams
    /// (Monthly) and an Enterprise (Monthly) plan, and its clients alternate between them starting with Teams. A
    /// Business Unit and all its clients have only Enterprise (Monthly). A Reseller's clients keep their own billing on
    /// Enterprise (Annually). Makes no Stripe calls.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The instance is self-hosted, or a user already has the email of a provider member or of a member of the first
    /// client. Nothing is written in any of these cases.
    /// </exception>
    public async Task<ProviderSeedResult> SeedAsync(ProviderOptions options)
    {
        globalSettings.ThrowIfSelfHosted("Providers");

        var password = options.Password ?? UserSeeder.DefaultPassword;

        return await (options.Type switch
        {
            ProviderType.Msp => SeedBillableAsync(options, password,
            [
                (PlanType.TeamsMonthly, options.TeamsSeatMinimum),
                (PlanType.EnterpriseMonthly, options.EnterpriseSeatMinimum)
            ]),
            ProviderType.BusinessUnit => SeedBillableAsync(options, password,
            [
                (PlanType.EnterpriseMonthly, options.EnterpriseSeatMinimum)
            ]),
            ProviderType.Reseller => SeedResellerAsync(options, password)
        });
    }

    private async Task<ProviderSeedResult> SeedBillableAsync(
        ProviderOptions options, string password, (PlanType PlanType, int SeatMinimum)[] plans)
    {
        var members = CreateMembers(options, password);
        await ThrowIfAnyMemberExistsAsync(members);

        // Clients come first so that a collision on the first one leaves the database unchanged.
        var clients = await SeedClientsAsync(options, password, [.. plans.Select(p => p.PlanType)]);

        var provider = ProviderSeeder.Create(
            new ProviderSeed { Name = options.Name, Domain = options.Domain, Type = options.Type, UseEvents = true },
            deps.ManglerService);
        var providerKey = RustSdkService.GenerateOrganizationKeys().Key;

        await providerRepository.CreateAsync(provider);
        await SaveMembersAsync(provider, providerKey, members);
        foreach (var (planType, seatMinimum) in plans)
        {
            await providerPlanRepository.CreateAsync(
                ProviderPlanSeeder.Create(provider, planType, seatMinimum, SumSeats(clients, planType)));
        }

        foreach (var client in clients)
        {
            client.Organization.ConvertToManagedClient(provider, client.Organization.PlanType);
            await organizationRepository.ReplaceAsync(client.Organization);
            await providerOrganizationRepository.CreateAsync(
                ProviderOrganizationSeeder.Create(provider, client.Organization, client.OrganizationKey, providerKey));
        }

        return ToResult(provider, providerKey, members, password, clients);
    }

    private async Task<ProviderSeedResult> SeedResellerAsync(ProviderOptions options, string password)
    {
        // Clients come first so that a collision on the first one leaves the database unchanged.
        var clients = await SeedClientsAsync(options, password, [PlanType.EnterpriseAnnually]);

        var provider = ProviderSeeder.Create(
            new ProviderSeed
            {
                Name = options.Name,
                Domain = options.Domain,
                Type = options.Type,
                Status = ProviderStatusType.Created,
                UseEvents = true
            },
            deps.ManglerService);
        await providerRepository.CreateAsync(provider);

        foreach (var client in clients)
        {
            await providerOrganizationRepository.CreateAsync(
                ProviderOrganizationSeeder.CreateWithoutKey(provider, client.Organization));
        }

        return ToResult(provider, providerKey: null, members: [], password, clients);
    }

    private List<SeededMember> CreateMembers(ProviderOptions options, string password)
    {
        var adminEmail = string.IsNullOrWhiteSpace(options.AdminEmail) ? $"admin@{options.Domain}" : options.AdminEmail;
        (string Email, ProviderUserType Type)[] roster =
        [
            (adminEmail, ProviderUserType.ProviderAdmin),
            .. Enumerable.Range(1, options.ExtraAdmins)
                .Select(n => ($"admin{n}@{options.Domain}", ProviderUserType.ProviderAdmin)),
            .. Enumerable.Range(1, options.ServiceUsers)
                .Select(n => ($"service-user{n}@{options.Domain}", ProviderUserType.ServiceUser))
        ];

        return
        [
            .. roster.Select((member, index) =>
            {
                var (user, keys) = UserSeeder.Create(
                    new UserSeed
                    {
                        Email = member.Email,
                        Password = password,
                        KdfIterations = options.KdfIterations,
                        PoolIndex = (uint)index
                    },
                    deps.PasswordHasher,
                    deps.ManglerService);
                return new SeededMember(user, keys, member.Type);
            })
        ];
    }

    private async Task ThrowIfAnyMemberExistsAsync(List<SeededMember> members)
    {
        var existing = await userRepository.GetManyByEmailsAsync(members.Select(m => m.User.Email));
        if (existing.Any())
        {
            throw new InvalidOperationException(
                "A User with a provider member's email already exists in the database, so no rows were inserted. " +
                "To seed the provider again, turn on mangling: --mangle on the command line, or \"mangle\": true in the " +
                "scene request.");
        }
    }

    private async Task SaveMembersAsync(Provider provider, string providerKey, List<SeededMember> members)
    {
        foreach (var (user, _, type) in members)
        {
            // Saving a User replaces its ID, so the membership has to be built after this line.
            await userRepository.CreateAsync(user);
            await providerUserRepository.CreateAsync(
                ProviderUserSeeder.CreateConfirmed(provider, user, type, providerKey));
        }
    }

    private async Task<List<SeededClient>> SeedClientsAsync(
        ProviderOptions options, string password, PlanType[] planTypes)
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
                PlanType = planTypes[(number - 1) % planTypes.Length],
                KdfIterations = options.KdfIterations,
                Password = password
            });
            var organization = await organizationRepository.GetByIdAsync(seeded.OrganizationId)
                ?? throw new InvalidOperationException($"Organization {seeded.OrganizationId} not found.");
            var organizationKey = seeded.Credentials.OrganizationKeyB64
                ?? throw new InvalidOperationException($"Organization {seeded.OrganizationId} has no key.");

            clients.Add(new SeededClient(organization, organizationKey, seeded.OwnerEmail, seeded.Credentials.Users));
        }

        return clients;
    }

    private static ProviderSeedResult ToResult(
        Provider provider,
        string? providerKey,
        List<SeededMember> members,
        string password,
        List<SeededClient> clients) =>
        new(
            provider.Id,
            [.. members.Select(m => new ProviderMemberSeedResult(m.User.Email, m.Type))],
            password,
            [.. clients.Select(c => new ProviderClientSeedResult(c.Organization.Id, c.OwnerEmail))],
            SeedCredentials.ForProvider(
                new SeededProviderKeys
                {
                    ProviderId = provider.Id,
                    ProviderKeyB64 = providerKey,
                    Clients =
                    [
                        .. clients.Select(c => new SeededClientKey
                        {
                            OrganizationId = c.Organization.Id,
                            OrganizationKeyB64 = c.OrganizationKey
                        })
                    ]
                },
                [
                    .. members.Select(m => SeededUserCredentials.ForUser(m.User, m.Keys)),
                    .. clients.SelectMany(c => c.Users)
                ]));

    private static int SumSeats(List<SeededClient> clients, PlanType planType) =>
        clients.Where(c => c.Organization.PlanType == planType).Sum(c => c.Organization.Seats ?? 0);

    private sealed record SeededMember(User User, UserKeys Keys, ProviderUserType Type);

    private sealed record SeededClient(
        Organization Organization,
        string OrganizationKey,
        string? OwnerEmail,
        IReadOnlyList<SeededUserCredentials> Users);
}
