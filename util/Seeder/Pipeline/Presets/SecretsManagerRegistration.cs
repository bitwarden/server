using Bit.Seeder.Extensions;
using Bit.Seeder.Factories;
using Bit.Seeder.Models;
using Bit.Seeder.Steps;

namespace Bit.Seeder.Pipeline.Presets;

internal sealed class SecretsManagerRegistration : IPresetRegistration
{
    IEnumerable<string> IPresetRegistration.OrganizationOnlyFields(SeedPreset preset)
    {
        if (preset.Secrets is not null)
        {
            yield return "secrets";
        }

        if (preset.SecretsManagerGrants is { Count: > 0 })
        {
            yield return "secretsManagerGrants";
        }
    }

    void IPresetRegistration.Validate(OrganizationPreset preset)
    {
        var roster = preset.Blocks.Roster?.Fixture is { } rosterFixture
            ? preset.Reader.Read<SeedRoster>($"rosters.{rosterFixture}")
            : null;
        var catalog = preset.Blocks.Secrets?.Fixture is { } secretsFixture
            ? preset.Reader.Read<SeedSecretCatalog>($"secrets.{secretsFixture}")
            : null;

        ValidateSubscription(preset, roster);
        ValidateSecrets(preset, catalog);
        ValidateGrants(preset, roster, catalog);
    }

    void IPresetRegistration.Register(OrganizationPreset preset, RecipeBuilder builder)
    {
        if (preset.Blocks.Secrets?.Fixture is { } fixture)
        {
            builder.UseSecrets(fixture);
            builder.UseMachineAccounts(fixture);
        }
        else if (preset.Blocks.Secrets is { } secrets)
        {
            builder.AddSecrets(secrets.Count, secrets.Projects);
            builder.AddMachineAccounts(secrets.MachineAccounts);
        }

        if (preset.Blocks.SecretsManagerGrants is { Count: > 0 } grants)
        {
            builder.AddSecretsManagerGrants(grants);
        }
    }

    private static void ValidateSubscription(OrganizationPreset preset, SeedRoster? roster)
    {
        if (preset.Organization.SecretsManager is not { } secretsManager ||
            ResolveOrganizationSeats(preset) is not { } seats)
        {
            return;
        }

        PlanFeatures.ValidateSecretsManagerSubscription(
            $"Preset '{preset.Name}'",
            preset.PlanType,
            seats,
            CountOccupiedSeats(preset, roster),
            secretsManager.Seats,
            secretsManager.MachineAccountLimit);
    }

    private static int? ResolveOrganizationSeats(OrganizationPreset preset)
    {
        var org = preset.Organization;
        // The fixture's domain wins here, as in CreateOrganizationStep; the generator uses the preset's.
        var domain = preset.OrganizationFixture is { } fixture ? fixture.Domain : org.Domain;

        return domain is null ? org.Seats : CreateOrganizationStep.ResolveSeats(org.Seats, preset.PlanType, domain);
    }

    private static int CountOccupiedSeats(OrganizationPreset preset, SeedRoster? roster)
    {
        if (roster is not null)
        {
            return roster.Users.Count + (roster.HasOwner ? 0 : 1);
        }

        return 1 + (preset.Blocks.Users is { } users
            ? CreateUsersStep.CountSeatOccupants(users.Count, users.RealisticStatusMix, preset.StatusMix)
            : 0);
    }

    private static void ValidateSecrets(OrganizationPreset preset, SeedSecretCatalog? catalog)
    {
        if (preset.Blocks.Secrets is not { } secrets)
        {
            return;
        }

        if (preset.Organization.SecretsManager is null)
        {
            throw preset.Rejected(
                "has 'secrets' but no 'organization.secretsManager', so nobody could open them. " +
                "Add 'organization.secretsManager', or remove 'secrets'.");
        }

        var projectCount = catalog?.Projects.Count ?? secrets.Projects;
        var projectLimit = PlanFeatures.ResolveProjectLimit(preset.PlanType);
        if (projectCount > projectLimit)
        {
            throw preset.Rejected(
                $"has {projectCount} Secrets Manager projects, but the Free plan allows {projectLimit}.");
        }

        if (catalog is null)
        {
            ValidateMachineAccountCount(preset, secrets.MachineAccounts, "asks for");
            return;
        }

        var repeated = catalog.Projects.GroupBy(p => p.Name).Where(g => g.Count() > 1).Select(g => $"'{g.Key}'").ToList();
        if (repeated.Count > 0)
        {
            throw preset.Rejected(
                $"uses secrets fixture '{secrets.Fixture}', which lists {string.Join(", ", repeated)} " +
                "more than once in 'projects'. Secrets refer to projects by name, so names must be unique.");
        }

        var projects = catalog.Projects.Select(p => p.Name).ToHashSet();
        var unknown = catalog.Secrets
            .Where(s => s.Project is not null && !projects.Contains(s.Project))
            .Select(s => $"'{s.Key}' in '{s.Project}'")
            .ToList();
        if (unknown.Count > 0)
        {
            throw preset.Rejected(
                $"uses secrets fixture '{secrets.Fixture}', which puts secrets in projects it " +
                $"doesn't list: {string.Join(", ", unknown)}. Add the projects to the fixture's 'projects'.");
        }

        ValidateMachineAccounts(preset, catalog.MachineAccounts ?? []);
    }

    private static void ValidateMachineAccounts(OrganizationPreset preset, List<SeedMachineAccount> machineAccounts)
    {
        var fixture = preset.Blocks.Secrets?.Fixture;
        var repeated = machineAccounts.GroupBy(m => m.Name).Where(g => g.Count() > 1).Select(g => $"'{g.Key}'").ToList();
        if (repeated.Count > 0)
        {
            throw preset.Rejected(
                $"uses secrets fixture '{fixture}', which lists {string.Join(", ", repeated)} " +
                "more than once in 'machineAccounts'. Grants refer to machine accounts by name, so names must be unique.");
        }

        ValidateMachineAccountCount(preset, machineAccounts.Count, $"uses secrets fixture '{fixture}', which has");
    }

    private static void ValidateMachineAccountCount(OrganizationPreset preset, int count, string source)
    {
        var limit = PlanFeatures.ResolveMachineAccountLimit(
            preset.PlanType, preset.Organization.SecretsManager?.MachineAccountLimit);
        if (count > limit)
        {
            throw preset.Rejected(
                $"{source} {count} machine accounts, " +
                $"but the organization's limit is {limit}. Raise 'organization.secretsManager.machineAccountLimit', " +
                "or remove machine accounts.");
        }
    }

    /// <summary>
    /// Members and groups match in any case, as the roster step resolves them; projects and machine accounts match
    /// exactly.
    /// </summary>
    private static void ValidateGrants(OrganizationPreset preset, SeedRoster? roster, SeedSecretCatalog? catalog)
    {
        var listedNames = new Dictionary<string, HashSet<string>>
        {
            ["user"] = new((roster?.Users ?? []).Select(u => u.EmailPrefix), StringComparer.OrdinalIgnoreCase),
            ["group"] = new((roster?.Groups ?? []).Select(g => g.Name), StringComparer.OrdinalIgnoreCase),
            ["project"] = [.. (catalog?.Projects ?? []).Select(p => p.Name)],
            ["machine account"] = [.. (catalog?.MachineAccounts ?? []).Select(m => m.Name)]
        };

        var fixtureGrants = (catalog?.MachineAccounts ?? []).SelectMany(m => (m.Grants ?? []).Select(g =>
            new NamedGrant(new("machine account", m.Name), new("project", g.Project), g.Read, g.Write)));
        var presetGrants = (preset.Blocks.SecretsManagerGrants ?? []).Select(g => ParseGrant(preset, g));

        var grants = fixtureGrants.Concat(presetGrants)
            .Select(g => g with { Grantee = RequireListed(g, g.Grantee), Target = RequireListed(g, g.Target) })
            .ToList();

        if (grants.Find(g => !g.Read) is { } unreadable)
        {
            throw preset.Rejected(
                $"grants {unreadable.Grantee} access to {unreadable.Target} without read. " +
                "Every grant must have read; remove '\"read\": false', or remove the grant.");
        }

        grants.DistinctOrThrowIfConflicting(
            g => (g.Grantee, g.Target),
            g => (g.Read, g.Write),
            pair => $"Preset '{preset.Name}' has two different grants for {pair.Grantee} on {pair.Target}. Keep one of them.");

        GrantParty RequireListed(NamedGrant grant, GrantParty party) =>
            listedNames[party.Kind].TryGetValue(party.Name, out var listedName)
                ? party with { Name = listedName }
                : throw preset.Rejected(
                    $"has a grant for {grant.Grantee} on {grant.Target}, but its fixtures list no {party}.");
    }

    private static NamedGrant ParseGrant(OrganizationPreset preset, SeedSecretsManagerGrant grant)
    {
        GrantParty? grantee = (grant.User, grant.Group) switch
        {
            ({ } user, null) => new("user", user),
            (null, { } group) => new("group", group),
            _ => null
        };
        GrantParty? target = (grant.Project, grant.MachineAccount) switch
        {
            ({ } project, null) => new("project", project),
            (null, { } machineAccount) => new("machine account", machineAccount),
            _ => null
        };

        if (grantee is null || target is null)
        {
            (string Field, string? Name)[] fields =
            [
                ("user", grant.User),
                ("group", grant.Group),
                ("project", grant.Project),
                ("machineAccount", grant.MachineAccount)
            ];
            var named = fields.Where(f => f.Name is not null).Select(f => $"{f.Field} '{f.Name}'").DefaultIfEmpty("nothing");

            throw preset.Rejected(
                $"has a 'secretsManagerGrants' entry that names {string.Join(", ", named)}. " +
                "Each entry must name one 'user' or 'group', and one 'project' or 'machineAccount'.");
        }

        return new NamedGrant(grantee, target, grant.Read, grant.Write);
    }

    private sealed record NamedGrant(GrantParty Grantee, GrantParty Target, bool Read, bool Write);

    private sealed record GrantParty(string Kind, string Name)
    {
        public override string ToString() => $"{Kind} '{Name}'";
    }
}
