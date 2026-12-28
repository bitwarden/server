using System.Text.Json;
using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.Utilities;
using Bit.Core.Exceptions;
using Bit.Seeder.Data.Distributions;
using Bit.Seeder.Data.Enums;
using Bit.Seeder.Factories;
using Bit.Seeder.Options;
using CommandDotNet;

// Aliased because this class has its own string PlanType property, which would otherwise shadow the enum.
using CorePlanType = Bit.Core.Billing.Enums.PlanType;

namespace Bit.SeederUtility.Commands;

/// <summary>
/// CLI argument model for the organization command.
/// Maps to <see cref="OrganizationVaultOptions"/> for the Seeder library.
/// </summary>
public class OrganizationArgs : IArgumentModel
{
    [Option('n', "name", Description = "Name of organization")]
    public string Name { get; set; } = null!;

    [Option('u', "users", Description = "Number of users to generate (minimum 1)")]
    public int Users { get; set; }

    [Option('d', "domain", Description = "Email domain for users")]
    public string Domain { get; set; } = null!;

    [Option("claimed-domain", Description = "Claimed (verified) domain to seed. Repeat to add multiple, e.g. --claimed-domain acme.example --claimed-domain hr.acme.example")]
    public List<string>? ClaimedDomains { get; set; }

    [Option('c', "ciphers", Description = "Number of ciphers to create (default: 0, no vault data)")]
    public int? Ciphers { get; set; }

    [Option('g', "groups", Description = "Number of groups to create (default: 0, no groups)")]
    public int? Groups { get; set; }

    [Option("collections", Description = "Number of collections to create (default: 0). Required for density profiles to be useful.")]
    public int? Collections { get; set; }

    [Option("density", Description = "Named density profile: balanced, highPerm, highCollection, broad, minimal, groupHeavy, or sparse")]
    public string? Density { get; set; }

    [Option('m', "mix-user-statuses", Description = "Use realistic status mix (85% confirmed, 5% each invited/accepted/revoked). Requires >= 10 users.")]
    public bool MixStatuses { get; set; } = true;

    [Option('o', "org-structure", Description = "Org structure for collections: Traditional, Spotify, Modern, Government, SchoolDistrict, Healthcare, or Startup")]
    public string? Structure { get; set; }

    [Option('r', "region", Description = "Geographic region for names: NorthAmerica, Europe, AsiaPacific, LatinAmerica, MiddleEast, Africa, or Global")]
    public string? Region { get; set; }

    [Option("mangle", Description = "Enable mangling for test isolation")]
    public bool Mangle { get; set; } = false;

    [Option("no-data-protection", Description = "Write User.Key and User.MasterPassword without the server's data protection, so a server with different data-protection keys can read them. DEV/QA only")]
    public bool NoDataProtection { get; set; }

    [Option("password", Description = "Password for all seeded accounts (default: asdfasdfasdf)")]
    public string? Password { get; set; }

    [Option("owner-email", Description = "Override the organization owner email (default: owner@<domain>). Must not already exist in the User table; add --mangle to make repeat runs unique.")]
    public string? OwnerEmail { get; set; }

    [Option("plan-type", Description = "Billing plan type: free, teams-monthly, teams-annually, enterprise-monthly, enterprise-annually, teams-starter, families-annually. Defaults to enterprise-annually.")]
    public string PlanType { get; set; } = "enterprise-annually";

    [Option("kdf-iterations", Description = "KDF iteration count for all seeded users (default: 5000). Use 600000 for production-realistic e2e testing.")]
    public int KdfIterations { get; set; } = 5_000;

    [Option("auto-confirm-users", Description = "Automatically confirm invited users without manual approval")]
    public bool? UseAutomaticUserConfirmation { get; set; }

    [Option("allow-admin-collection-access", Description = "Allow admins/owners to access all collection items")]
    public bool? AllowAdminAccessToAllCollectionItems { get; set; }

    [Option("limit-item-deletion", Description = "Restrict item deletion to members with Can Manage permission")]
    public bool? LimitItemDeletion { get; set; }

    [Option("limit-collection-creation", Description = "Restrict collection creation to admins/owners")]
    public bool? LimitCollectionCreation { get; set; }

    [Option("limit-collection-deletion", Description = "Restrict collection deletion to admins/owners")]
    public bool? LimitCollectionDeletion { get; set; }

    [Option("use-pam", Description = "Enable Privileged Access Management for the organization. Seeded members are created with PAM access.")]
    public bool? UsePam { get; set; }

    [Option("policy", Description = "Policy to turn on, with optional JSON settings. Repeat to add multiple, e.g. --policy singleOrg --policy 'resetPassword={\"autoEnrollEnabled\":true}'")]
    public List<string>? Policies { get; set; }

    [Option("use-sm", Description = "Enable Secrets Manager. Every seeded member gets Secrets Manager access. Not valid on families-annually.")]
    public bool UseSecretsManager { get; set; }

    [Option("sm-seats", Description = "Secrets Manager seats (default: the organization's seats, or 2 on free). Requires --use-sm.")]
    public int? SmSeats { get; set; }

    [Option("sm-machine-account-limit", Description = "Secrets Manager machine account limit (default: the plan's base: 50 on enterprise and teams-annually, 20 on teams-monthly and teams-starter, 3 on free). Requires --use-sm.")]
    public int? SmMachineAccountLimit { get; set; }

    [Option("sm-projects", Description = "Number of Secrets Manager projects to create (default: 0). Requires --use-sm.")]
    public int? SmProjects { get; set; }

    [Option("sm-secrets", Description = "Number of Secrets Manager secrets to create (default: 0). Without --sm-projects, none is in a project. Requires --use-sm.")]
    public int? SmSecrets { get; set; }

    [Option("sm-machine-accounts", Description = "Number of Secrets Manager machine accounts to create, up to the machine account limit (default: 0). They have no access tokens or access policies. Requires --use-sm.")]
    public int? SmMachineAccounts { get; set; }

    [Option("stripe-billing", Description = "Create a real Stripe test-environment customer and subscription for the organization. Requires a sk_test_ key and pricingUri; not valid with --plan-type free.")]
    public bool StripeBilling { get; set; }

    [Option("skip-trial", Description = "Start the subscription active instead of trialing (charges the Stripe test card). Requires --stripe-billing.")]
    public bool SkipTrial { get; set; }

    [Option("trial-days", Description = "Trial length in days, 1-30 (default: 30). Requires --stripe-billing; not valid with --skip-trial.")]
    public int? TrialDays { get; set; }

    [Option("stripe-card", Description = "Stripe test card: visa (default), mastercard, amex, fails-on-charge, or requires-authentication. Requires --stripe-billing.")]
    public string? StripeCard { get; set; }

    [Option("stripe-address", Description = "Billing address: us (default), us-alaska, de, de-vat, or ph. Requires --stripe-billing.")]
    public string? StripeAddress { get; set; }

    public void Validate()
    {
        if (Users < 1)
        {
            throw new ArgumentException("Users must be at least 1.");
        }

        if (!Domain.EndsWith(".example", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Domain must end with '.example' (RFC 2606). Example: myorg.example");
        }

        if (!string.IsNullOrEmpty(Structure))
        {
            ParseOrgStructure(Structure);
        }

        if (!string.IsNullOrEmpty(Region))
        {
            ParseGeographicRegion(Region);
        }

        if (!string.IsNullOrEmpty(Density))
        {
            DensityProfiles.Parse(Density);
        }

        var planType = PlanFeatures.Parse(PlanType);

        ParsePolicies(Policies);

        StripeBillingArgs.Validate(StripeBilling, SkipTrial, TrialDays, StripeCard, StripeAddress);

        if (StripeBilling && planType == CorePlanType.Free)
        {
            throw new ArgumentException(
                "The Free plan has no Stripe subscription. Choose a paid --plan-type or drop --stripe-billing.");
        }

        if (!UseSecretsManager)
        {
            (string Name, int? Value)[] smFlags =
            [
                ("--sm-seats", SmSeats),
                ("--sm-machine-account-limit", SmMachineAccountLimit),
                ("--sm-projects", SmProjects),
                ("--sm-secrets", SmSecrets),
                ("--sm-machine-accounts", SmMachineAccounts)
            ];
            var given = smFlags.Where(f => f.Value.HasValue).Select(f => f.Name).ToList();
            if (given.Count > 0)
            {
                throw new ArgumentException(
                    $"Only a Secrets Manager organization can use {string.Join(", ", given)}. Add --use-sm or drop them.");
            }
        }

        if (KdfIterations < 5_000)
        {
            throw new ArgumentException("KDF iterations must be at least 5,000.");
        }

        if (!string.IsNullOrWhiteSpace(OwnerEmail) && !OwnerEmail.Contains('@'))
        {
            throw new ArgumentException("--owner-email must be a valid email address (must contain '@').");
        }
    }

    public OrganizationVaultOptions ToOptions() => new()
    {
        Name = Name,
        Domain = Domain,
        Users = Users,
        Ciphers = Ciphers ?? 0,
        Projects = SmProjects ?? 0,
        Secrets = SmSecrets ?? 0,
        MachineAccounts = SmMachineAccounts ?? 0,
        Groups = Groups ?? 0,
        Collections = Collections ?? 0,
        ClaimedDomains = ClaimedDomains ?? [],
        Policies = ParsePolicies(Policies),
        RealisticStatusMix = MixStatuses,
        StructureModel = ParseOrgStructure(Structure),
        Region = ParseGeographicRegion(Region),
        Density = DensityProfiles.Parse(Density),
        Password = Password,
        OwnerEmail = OwnerEmail,
        PlanType = PlanFeatures.Parse(PlanType),
        KdfIterations = KdfIterations,
        StripeBilling = StripeBillingArgs.ToOptions(StripeBilling, SkipTrial, TrialDays, StripeCard, StripeAddress),
        Overrides = new()
        {
            UseAutomaticUserConfirmation = UseAutomaticUserConfirmation,
            AllowAdminAccessToAllCollectionItems = AllowAdminAccessToAllCollectionItems,
            LimitItemDeletion = LimitItemDeletion,
            LimitCollectionCreation = LimitCollectionCreation,
            LimitCollectionDeletion = LimitCollectionDeletion,
            UsePam = UsePam,
            SecretsManager = UseSecretsManager
                ? new SecretsManagerOptions { Seats = SmSeats, MachineAccountLimit = SmMachineAccountLimit }
                : null,
        },
    };

    private static List<(PolicyType Type, bool Enabled, string? Data)> ParsePolicies(List<string>? policies)
    {
        if (policies is not { Count: > 0 })
        {
            return [];
        }

        var parsed = policies.Select(ParsePolicy).ToList();
        var types = parsed.Select(p => p.Type).ToList();

        var repeated = types.GroupBy(t => t).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (repeated.Count > 0)
        {
            throw new ArgumentException($"--policy lists {string.Join(", ", repeated)} more than once.");
        }

        var missingSingleOrg = PolicyRules.FindMissingSingleOrg(types);
        if (missingSingleOrg.Count > 0)
        {
            throw new ArgumentException(
                $"--policy {string.Join(", ", missingSingleOrg)} requires the SingleOrg policy. Add --policy singleOrg.");
        }

        return parsed;
    }

    private static (PolicyType Type, bool Enabled, string? Data) ParsePolicy(string policy)
    {
        // The JSON can contain '=' too, so only the first one separates the name from the settings.
        var parts = policy.Split('=', 2);
        if (!PolicyRules.TryParseName(parts[0], out var type))
        {
            throw new ArgumentException(
                $"--policy has unknown policy '{parts[0]}'. Valid values: {string.Join(", ", PolicyRules.ValidNames)}.");
        }

        if (parts.Length == 1)
        {
            return (type, true, null);
        }

        try
        {
            var data = JsonSerializer.Deserialize<Dictionary<string, object>>(parts[1])
                ?? throw new JsonException();
            return (type, true, PolicyDataValidator.ValidateAndSerialize(data, type));
        }
        catch (JsonException)
        {
            throw new ArgumentException($"--policy {type} settings must be a JSON object.");
        }
        catch (BadRequestException ex)
        {
            throw new ArgumentException($"--policy {type} has invalid settings. {ex.Message}");
        }
    }

    private static OrgStructureModel? ParseOrgStructure(string? structure)
    {
        if (string.IsNullOrEmpty(structure))
        {
            return null;
        }

        return structure.ToLowerInvariant() switch
        {
            "traditional" => OrgStructureModel.Traditional,
            "spotify" => OrgStructureModel.Spotify,
            "modern" => OrgStructureModel.Modern,
            "government" => OrgStructureModel.Government,
            "schooldistrict" => OrgStructureModel.SchoolDistrict,
            "healthcare" => OrgStructureModel.Healthcare,
            "startup" => OrgStructureModel.Startup,
            _ => throw new ArgumentException(
                $"Unknown structure '{structure}'. Use: Traditional, Spotify, Modern, Government, SchoolDistrict, Healthcare, or Startup")
        };
    }

    private static GeographicRegion? ParseGeographicRegion(string? region)
    {
        if (string.IsNullOrEmpty(region))
        {
            return null;
        }

        return region.ToLowerInvariant() switch
        {
            "northamerica" => GeographicRegion.NorthAmerica,
            "europe" => GeographicRegion.Europe,
            "asiapacific" => GeographicRegion.AsiaPacific,
            "latinamerica" => GeographicRegion.LatinAmerica,
            "middleeast" => GeographicRegion.MiddleEast,
            "africa" => GeographicRegion.Africa,
            "global" => GeographicRegion.Global,
            _ => throw new ArgumentException($"Unknown region '{region}'. Use: NorthAmerica, Europe, AsiaPacific, LatinAmerica, MiddleEast, Africa, or Global")
        };
    }
}
