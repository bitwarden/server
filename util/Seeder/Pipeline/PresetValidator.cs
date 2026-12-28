using Bit.Core.AdminConsole.Enums;
using Bit.Core.Billing.Enums;
using Bit.Seeder.Data.Distributions;
using Bit.Seeder.Data.Enums;
using Bit.Seeder.Extensions;
using Bit.Seeder.Factories;
using Bit.Seeder.Models;
using Bit.Seeder.Services;
using Bit.Seeder.Steps;

namespace Bit.Seeder.Pipeline;

/// <summary>
/// Validates that a preset targets exactly one of organization or individual user,
/// and rejects organization settings that would build an invalid or silently incomplete recipe.
/// </summary>
internal static class PresetValidator
{
    internal static void Validate(Models.SeedPreset preset, string presetName, ISeedReader reader)
    {
        var hasOrg = preset.Organization is not null;
        var hasUser = preset.User is not null;

        if (hasOrg && hasUser)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' has both 'organization' and 'user'. " +
                "A preset must be one or the other.");
        }

        if (!hasOrg && !hasUser)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' has neither 'organization' nor 'user'. " +
                "Every preset must specify exactly one.");
        }

        if (hasUser)
        {
            ValidateIndividualFields(preset, presetName);
            ValidateNoOrganizationFields(preset, presetName);
        }
        else
        {
            ValidateAccessShape(preset, presetName);
            ValidatePolicies(preset, presetName);
            ValidateSso(preset, presetName);
            ValidateUsers(preset, presetName);
            ValidateSecretsManager(preset, presetName, reader);
            ValidateDefaultCollections(preset, presetName);
            ValidateSecrets(preset, presetName, reader);
            ValidateSecretsManagerGrants(preset, presetName, reader);
        }
    }

    /// <summary>
    /// <c>accessShape</c> replaces the density group, collection and assignment algorithms. Density settings it
    /// would silently ignore are rejected; cipher types, permissions, the orphan/archive/delete rates, personal
    /// ciphers and folders still apply. A roster can't be combined with shaped collections.
    /// </summary>
    private static void ValidateAccessShape(Models.SeedPreset preset, string presetName)
    {
        var shape = preset.AccessShape;
        if (shape is null)
        {
            return;
        }

        if (preset.Groups is not null && shape.Groups is null)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' has 'groups' and 'accessShape' but no 'accessShape.groups'. " +
                "Add an 'accessShape.groups' block, or drop 'accessShape' to use density groups.");
        }

        if (preset.Roster is not null && preset.Collections is not null)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' has 'roster' and 'accessShape' with 'collections'. " +
                "The roster's collections are registered first, so the shaped collection sizes would land on the " +
                "wrong collections; remove 'roster' or 'collections'.");
        }

        var density = preset.Density;
        var ignored = new List<string>();
        if (density?.Membership is not null)
        {
            ignored.Add("density.membership");
        }
        if (density?.CollectionFanOut is not null)
        {
            ignored.Add("density.collectionFanOut");
        }
        if (density?.DirectAccessRatio is not null)
        {
            ignored.Add("density.directAccessRatio");
        }
        if (density?.UserCollections is not null)
        {
            ignored.Add("density.userCollections");
        }
        if (density?.CipherAssignment?.Skew is not null)
        {
            ignored.Add("density.cipherAssignment.skew");
        }
        if (density?.CipherAssignment?.MultiCollectionRate is not null)
        {
            ignored.Add("density.cipherAssignment.multiCollectionRate");
        }
        if (density?.CipherAssignment?.MaxCollectionsPerCipher is not null)
        {
            ignored.Add("density.cipherAssignment.maxCollectionsPerCipher");
        }

        if (ignored.Count > 0)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' uses 'accessShape', which replaces {string.Join(", ", ignored)}. " +
                "Remove them, or set the equivalent under 'accessShape'.");
        }

        ValidateAccessShapeTopLevelBlocks(preset, shape, presetName);
        ValidateAccessShapeValues(shape, presetName);
        ValidateTotalAssignments(preset, shape, presetName);
    }

    /// <summary>
    /// Shaped groups run only with a top-level <c>groups</c> block, and shaped collections and grants only with a
    /// top-level <c>collections</c> block. Shape settings without their block would be silently ignored.
    /// </summary>
    private static void ValidateAccessShapeTopLevelBlocks(Models.SeedPreset preset, Models.SeedPresetAccessShape shape, string presetName)
    {
        if (preset.Collections is null)
        {
            var ignored = new List<string>();
            if (shape.Collections is not null)
            {
                ignored.Add("'accessShape.collections'");
            }
            if (shape.GroupGrants is not null)
            {
                ignored.Add("'accessShape.groupGrants'");
            }
            if (shape.DirectGrants is not null)
            {
                ignored.Add("'accessShape.directGrants'");
            }
            if (shape.InactiveAccessRate > 0)
            {
                ignored.Add("'accessShape.inactiveAccessRate'");
            }

            if (ignored.Count > 0)
            {
                throw new InvalidOperationException(
                    $"Preset '{presetName}' has {string.Join(", ", ignored)} but no 'collections', so no shaped " +
                    "collections are created and they would be ignored. Add 'collections.count', or remove them.");
            }
        }

        if (preset.Groups is null)
        {
            var ignored = new List<string>();
            if (shape.Groups is not null)
            {
                ignored.Add("'accessShape.groups'");
            }
            if (shape.GroupGrants is not null)
            {
                ignored.Add("'accessShape.groupGrants'");
            }

            if (ignored.Count > 0)
            {
                throw new InvalidOperationException(
                    $"Preset '{presetName}' has {string.Join(", ", ignored)} but no 'groups', so no groups are " +
                    "created. Add 'groups.count', or remove them.");
            }
        }

        if (preset.Collections is not null && preset.Ciphers is not { Fixture: null, Count: > 0 })
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' has 'accessShape' with 'collections' but no generated ciphers, so the shaped " +
                "collections would stay empty. Set 'ciphers.count' above 0, without 'ciphers.fixture'.");
        }
    }

    /// <summary>
    /// Values the schema limits but deserialization accepts: an empty histogram, a locality outside 0–1 and a wide
    /// group member cap that no group can meet.
    /// </summary>
    private static void ValidateAccessShapeValues(Models.SeedPresetAccessShape shape, string presetName)
    {
        var emptySizes = new List<string>();
        if (shape.Collections?.Sizes is { Count: 0 })
        {
            emptySizes.Add("'accessShape.collections.sizes'");
        }
        if (shape.Groups?.Sizes is { Count: 0 })
        {
            emptySizes.Add("'accessShape.groups.sizes'");
        }

        if (emptySizes.Count > 0)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' has an empty {string.Join(" and ", emptySizes)}. " +
                "Give each at least one bucket, or remove it.");
        }

        if (shape.Departments?.Locality is < 0 or > 1)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' has 'accessShape.departments.locality' {shape.Departments.Locality}; " +
                "it must be between 0 and 1.");
        }

        if (shape.GroupGrants?.WideGroups?.MaxMembers is < 1)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' has 'accessShape.groupGrants.wideGroups.maxMembers' " +
                $"{shape.GroupGrants.WideGroups.MaxMembers}; it must be at least 1.");
        }
    }

    /// <summary>
    /// <c>totalAssignments</c> must cover the hot collections, and the non-orphan ciphers must be able to fill it.
    /// The orphan count uses the same formula as <c>GenerateCiphersStep</c>.
    /// </summary>
    private static void ValidateTotalAssignments(Models.SeedPreset preset, Models.SeedPresetAccessShape shape, string presetName)
    {
        if (shape.Collections?.TotalAssignments is not { } totalAssignments)
        {
            return;
        }

        var hotItems = (shape.GroupGrants?.HotCollections ?? []).Sum();
        if (totalAssignments < hotItems)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' has 'accessShape.collections.totalAssignments' {totalAssignments}, below the " +
                $"{hotItems} items in 'accessShape.groupGrants.hotCollections'. Raise it to at least {hotItems}.");
        }

        // ValidateAccessShapeTopLevelBlocks has already required generated ciphers
        var cipherCount = preset.Ciphers!.Count;
        var assigned = cipherCount - (int)(cipherCount * (preset.Density?.CipherAssignment?.OrphanRate ?? 0));
        var maxPerCipher = shape.Collections.MaxCollectionsPerCipher ?? 1;
        var capacity = (long)assigned * maxPerCipher;
        if (capacity < totalAssignments * (1 - ShapeTargets.Tolerance))
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' has 'accessShape.collections.totalAssignments' {totalAssignments}, but " +
                $"{assigned} non-orphan ciphers with 'maxCollectionsPerCipher' {maxPerCipher} fill at most {capacity}. " +
                "Raise 'accessShape.collections.maxCollectionsPerCipher' (default 1) or 'ciphers.count', " +
                "lower 'density.cipherAssignment.orphanRate', or lower 'totalAssignments'.");
        }
    }

    /// <summary>
    /// Default collections exist only because the Organization Data Ownership policy created them, and only on
    /// plans with My Items.
    /// </summary>
    /// <remarks>
    /// The preset's <c>organization.planType</c> is the effective plan for inline and fixture orgs alike:
    /// organization fixtures carry no plan, and a missing planType means EnterpriseAnnually.
    /// </remarks>
    private static void ValidateDefaultCollections(Models.SeedPreset preset, string presetName)
    {
        var defaultCollections = preset.DefaultCollections;
        if (defaultCollections is null)
        {
            return;
        }

        if (!ParsePolicyTypes(preset.Policies?.Enable, presetName).Contains(PolicyType.OrganizationDataOwnership))
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' has 'defaultCollections' but doesn't enable organizationDataOwnership, " +
                "the policy that creates default collections. Add it to 'policies.enable'.");
        }

        var planType = preset.Organization!.PlanType;
        if (PlanFeatures.Parse(planType) is not (PlanType.EnterpriseAnnually or PlanType.EnterpriseMonthly))
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' has 'defaultCollections' on plan '{planType}', which has no My Items. " +
                "Use an enterprise plan.");
        }

        if (defaultCollections.NonEmptyRate is < 0 or > 1)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' has 'defaultCollections.nonEmptyRate' {defaultCollections.NonEmptyRate}; " +
                "it must be between 0 and 1.");
        }

        if (defaultCollections.DeletedRate is < 0)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' has 'defaultCollections.deletedRate' {defaultCollections.DeletedRate}; " +
                "it must be 0 or more.");
        }

        var tooSmall = (defaultCollections.Largest ?? []).Where(n => n < 1).ToList();
        if (tooSmall.Count > 0)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' has 'defaultCollections.largest' entries {string.Join(", ", tooSmall)}; " +
                "every entry must be at least 1.");
        }

        if (defaultCollections.Sizes is { Count: > 0 } sizes && sizes.All(b => b.Weight <= 0))
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' has 'defaultCollections.sizes' with no positive weight. " +
                "Give at least one bucket a weight above 0.");
        }

        // A name check rather than Enum.TryParse, which also accepts numbers and comma-joined names.
        var sizingNames = Enum.GetNames<DefaultCollectionSizing>();
        if (defaultCollections.Sizing is { } sizing && !sizingNames.Contains(sizing, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' has 'defaultCollections.sizing' '{sizing}'; " +
                $"valid values are {string.Join(", ", sizingNames)}.");
        }
    }

    /// <summary>
    /// A Key Connector SSO config needs a URL, a SAML provider (the only one the Seeder writes), an enterprise plan
    /// (the only plans with <c>UseKeyConnector</c>), and the Single Organization and Require SSO policies, which
    /// <c>SsoConfigService</c> requires before it saves a Key Connector config. A URL on any other decryption
    /// type would be silently dropped.
    /// </summary>
    private static void ValidateSso(Models.SeedPreset preset, string presetName)
    {
        var sso = preset.Sso;
        if (sso is null)
        {
            return;
        }

        var isKeyConnector = string.Equals(sso.EncryptionType, "keyConnector", StringComparison.OrdinalIgnoreCase);
        if (!isKeyConnector)
        {
            if (sso.KeyConnectorUrl is not null)
            {
                throw new InvalidOperationException(
                    $"Preset '{presetName}' has 'sso.keyConnectorUrl' but 'sso.encryptionType' is not 'keyConnector'. " +
                    "Remove the URL, or set 'encryptionType' to 'keyConnector'.");
            }

            return;
        }

        if (!Uri.TryCreate(sso.KeyConnectorUrl, UriKind.Absolute, out var url) ||
            (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' has 'sso.encryptionType' 'keyConnector' without a valid 'sso.keyConnectorUrl'. " +
                "Set it to the absolute http(s) URL of the Key Connector service.");
        }

        if (!string.Equals(sso.Provider ?? "saml", "saml", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' has a Key Connector SSO config with provider '{sso.Provider}'. " +
                "The Seeder writes SSO configs only for 'saml'; set 'sso.provider' to 'saml'.");
        }

        var planType = preset.Organization!.PlanType;
        if (PlanFeatures.Parse(planType) is not (PlanType.EnterpriseAnnually or PlanType.EnterpriseMonthly))
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' has a Key Connector SSO config on plan '{planType}', which can't use Key Connector. " +
                "Use an enterprise plan.");
        }

        var enabled = ParsePolicyTypes(preset.Policies?.Enable, presetName);
        var missing = new[] { PolicyType.SingleOrg, PolicyType.RequireSso }.Except(enabled).ToList();
        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' has a Key Connector SSO config without {string.Join(", ", missing)}. " +
                "The server requires the singleOrg and requireSso policies for Key Connector; add them to 'policies.enable'.");
        }
    }

    private static void ValidateUsers(Models.SeedPreset preset, string presetName)
    {
        var users = preset.Users;
        if (users is null)
        {
            return;
        }

        if (users.StatusMix is not null)
        {
            if (users.RealisticStatusMix)
            {
                throw new InvalidOperationException(
                    $"Preset '{presetName}' sets both 'users.statusMix' and 'users.realisticStatusMix'. " +
                    "Use one: 'statusMix' gives explicit weights, 'realisticStatusMix' the built-in 85/5/5/5 mix.");
            }

            ValidateStatusMixWeights(users.StatusMix, presetName);
        }

        if (users.AdminCount < 0 || users.AdminCount > users.Count)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' has 'users.adminCount' {users.AdminCount}; " +
                $"it must be between 0 and 'users.count' ({users.Count}).");
        }
    }

    private static void ValidateSecretsManager(Models.SeedPreset preset, string presetName, ISeedReader reader)
    {
        if (preset.Organization is not { SecretsManager: { } secretsManager } org)
        {
            return;
        }

        var planType = PlanFeatures.Parse(org.PlanType);
        if (ResolveOrganizationSeats(org, planType, reader) is not { } seats)
        {
            return;
        }

        PlanFeatures.ValidateSecretsManagerSubscription(
            $"Preset '{presetName}'",
            planType,
            seats,
            CountOccupiedSeats(preset, reader),
            secretsManager.Seats,
            secretsManager.MachineAccountLimit);
    }

    private static void ValidateSecrets(SeedPreset preset, string presetName, ISeedReader reader)
    {
        if (preset.Secrets is not { } secrets)
        {
            return;
        }

        if (preset.Organization is not { SecretsManager: not null })
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' has 'secrets' but no 'organization.secretsManager', so nobody could open them. " +
                "Add 'organization.secretsManager', or remove 'secrets'.");
        }

        var projectCount = secrets.Fixture is null
            ? secrets.Projects
            : reader.Read<SeedSecretCatalog>($"secrets.{secrets.Fixture}").Projects.Count;
        if (PlanFeatures.Parse(preset.Organization.PlanType) is PlanType.Free && projectCount > 3)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' has {projectCount} Secrets Manager projects, but the Free plan allows 3.");
        }

        if (secrets.Fixture is null)
        {
            return;
        }

        var file = reader.Read<SeedSecretCatalog>($"secrets.{secrets.Fixture}");
        var repeated = file.Projects.GroupBy(p => p.Name).Where(g => g.Count() > 1).Select(g => $"'{g.Key}'").ToList();
        if (repeated.Count > 0)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' uses secrets fixture '{secrets.Fixture}', which lists {string.Join(", ", repeated)} " +
                "more than once in 'projects'. Secrets refer to projects by name, so names must be unique.");
        }

        var projects = file.Projects.Select(p => p.Name).ToHashSet();
        var unknown = file.Secrets
            .Where(s => s.Project is not null && !projects.Contains(s.Project))
            .Select(s => $"'{s.Key}' in '{s.Project}'")
            .ToList();
        if (unknown.Count > 0)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' uses secrets fixture '{secrets.Fixture}', which puts secrets in projects it " +
                $"doesn't list: {string.Join(", ", unknown)}. Add the projects to the fixture's 'projects'.");
        }

        ValidateMachineAccounts(preset.Organization, file.MachineAccounts ?? [], secrets.Fixture, presetName);
    }

    private static void ValidateMachineAccounts(
        SeedPresetOrganization org, List<SeedMachineAccount> machineAccounts, string fixture, string presetName)
    {
        var repeated = machineAccounts.GroupBy(m => m.Name).Where(g => g.Count() > 1).Select(g => $"'{g.Key}'").ToList();
        if (repeated.Count > 0)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' uses secrets fixture '{fixture}', which lists {string.Join(", ", repeated)} " +
                "more than once in 'machineAccounts'. Grants refer to machine accounts by name, so names must be unique.");
        }

        var limit = PlanFeatures.ResolveMachineAccountLimit(
            PlanFeatures.Parse(org.PlanType), org.SecretsManager?.MachineAccountLimit);
        if (machineAccounts.Count > limit)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' uses secrets fixture '{fixture}', which has {machineAccounts.Count} machine accounts, " +
                $"but the organization's limit is {limit}. Raise 'organization.secretsManager.machineAccountLimit', " +
                "or remove machine accounts.");
        }
    }

    /// <summary>
    /// Checks the preset's own grants together with the project grants of its fixture's machine accounts. Members and
    /// groups match in any case, as the roster step resolves them; projects and machine accounts match exactly.
    /// </summary>
    private static void ValidateSecretsManagerGrants(SeedPreset preset, string presetName, ISeedReader reader)
    {
        var roster = preset.Roster?.Fixture is { } rosterFixture
            ? reader.Read<SeedRoster>($"rosters.{rosterFixture}")
            : null;
        var catalog = preset.Secrets?.Fixture is { } secretsFixture
            ? reader.Read<SeedSecretCatalog>($"secrets.{secretsFixture}")
            : null;

        var listedNames = new Dictionary<string, HashSet<string>>
        {
            ["user"] = new((roster?.Users ?? []).Select(u => u.EmailPrefix), StringComparer.OrdinalIgnoreCase),
            ["group"] = new((roster?.Groups ?? []).Select(g => g.Name), StringComparer.OrdinalIgnoreCase),
            ["project"] = [.. (catalog?.Projects ?? []).Select(p => p.Name)],
            ["machine account"] = [.. (catalog?.MachineAccounts ?? []).Select(m => m.Name)]
        };

        var fixtureGrants = (catalog?.MachineAccounts ?? []).SelectMany(m => (m.Grants ?? []).Select(g =>
            new NamedGrant(new("machine account", m.Name), new("project", g.Project), g.Read, g.Write)));
        var presetGrants = (preset.SecretsManagerGrants ?? []).Select(g => ParseGrant(g, presetName));

        var grants = fixtureGrants.Concat(presetGrants)
            .Select(g => g with { Grantee = RequireListed(g, g.Grantee), Target = RequireListed(g, g.Target) })
            .ToList();

        if (grants.Find(g => !g.Read) is { } unreadable)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' grants {unreadable.Grantee} access to {unreadable.Target} without read. " +
                "Every grant must have read; remove '\"read\": false', or remove the grant.");
        }

        grants.DistinctOrThrowIfConflicting(
            g => (g.Grantee, g.Target),
            g => (g.Read, g.Write),
            pair => $"Preset '{presetName}' has two different grants for {pair.Grantee} on {pair.Target}. Keep one of them.");

        GrantParty RequireListed(NamedGrant grant, GrantParty party) =>
            listedNames[party.Kind].TryGetValue(party.Name, out var listedName)
                ? party with { Name = listedName }
                : throw new InvalidOperationException(
                    $"Preset '{presetName}' has a grant for {grant.Grantee} on {grant.Target}, but its fixtures list no {party}.");
    }

    private static NamedGrant ParseGrant(SeedSecretsManagerGrant grant, string presetName)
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

            throw new InvalidOperationException(
                $"Preset '{presetName}' has a 'secretsManagerGrants' entry that names {string.Join(", ", named)}. " +
                "Each entry must name one 'user' or 'group', and one 'project' or 'machineAccount'.");
        }

        return new NamedGrant(grantee, target, grant.Read, grant.Write);
    }

    private sealed record NamedGrant(GrantParty Grantee, GrantParty Target, bool Read, bool Write);

    private sealed record GrantParty(string Kind, string Name)
    {
        public override string ToString() => $"{Kind} '{Name}'";
    }

    private static int? ResolveOrganizationSeats(Models.SeedPresetOrganization org, PlanType planType, ISeedReader reader)
    {
        var domain = org.Fixture is not null
            ? reader.Read<Models.SeedOrganization>($"organizations.{org.Fixture}").Domain
            : org.Domain;

        return domain is null ? org.Seats : CreateOrganizationStep.ResolveSeats(org.Seats, planType, domain);
    }

    private static int CountOccupiedSeats(Models.SeedPreset preset, ISeedReader reader)
    {
        if (preset.Roster?.Fixture is { } rosterFixture)
        {
            var roster = reader.Read<Models.SeedRoster>($"rosters.{rosterFixture}");
            return roster.Users.Count + (roster.HasOwner ? 0 : 1);
        }

        return 1 + (preset.Users is { } users
            ? CreateUsersStep.CountSeatOccupants(
                users.Count, users.RealisticStatusMix, PresetLoader.ParseStatusMix(users.StatusMix))
            : 0);
    }

    /// <summary>
    /// Rejects weights that would make the normalized distribution invalid: a negative weight gives a negative
    /// bucket count, and an all-zero mix divides by zero.
    /// </summary>
    private static void ValidateStatusMixWeights(Models.SeedPresetStatusMix mix, string presetName)
    {
        (string Field, double Weight)[] weights =
        [
            ("confirmed", mix.Confirmed),
            ("invited", mix.Invited),
            ("accepted", mix.Accepted),
            ("revoked", mix.Revoked),
        ];

        var negative = weights.Where(w => w.Weight < 0).Select(w => w.Field).ToList();
        if (negative.Count > 0)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' has 'users.statusMix' with a negative weight for {string.Join(", ", negative)}. " +
                "Weights must be 0 or more.");
        }

        if (weights.All(w => w.Weight <= 0))
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' has 'users.statusMix' with no positive weight. " +
                "Give at least one of confirmed, invited, accepted, revoked a weight above 0.");
        }
    }

    private static void ValidatePolicies(Models.SeedPreset preset, string presetName)
    {
        var policies = preset.Policies;
        if (policies is null)
        {
            return;
        }

        if (policies.EnableAll is not null || policies.Except is not null)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' uses 'policies.enableAll'/'except', which are not supported. " +
                "List the policies in 'policies.enable' instead.");
        }

        var enabled = ParseDistinctPolicyTypes(policies.Enable, "policies.enable", presetName);
        var disabled = ParseDistinctPolicyTypes(policies.Disable, "policies.disable", presetName);

        var both = enabled.Intersect(disabled).ToList();
        if (both.Count > 0)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' lists {string.Join(", ", both)} in both 'policies.enable' and 'policies.disable'.");
        }

        var orphanData = ParsePolicyTypes(policies.Data?.Keys, presetName).Except(enabled).Except(disabled).ToList();
        if (orphanData.Count > 0)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' has 'policies.data' for {string.Join(", ", orphanData)}, " +
                "which is in neither 'policies.enable' nor 'policies.disable'.");
        }

        var missingSingleOrg = PolicyRules.FindMissingSingleOrg(enabled);
        if (missingSingleOrg.Count > 0)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' enables {string.Join(", ", missingSingleOrg)} without singleOrg. " +
                "The server requires the Single Organization policy for these; add 'singleOrg' to 'policies.enable'.");
        }
    }

    /// <summary>
    /// Parses one policy list and rejects repeated names, which would otherwise create two rows of one type
    /// and fail the (OrganizationId, Type) unique index at commit time.
    /// </summary>
    private static HashSet<PolicyType> ParseDistinctPolicyTypes(IEnumerable<string>? names, string field, string presetName)
    {
        var types = ParsePolicyTypes(names, presetName);
        var repeated = types.GroupBy(t => t).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (repeated.Count > 0)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' lists {string.Join(", ", repeated)} more than once in '{field}'.");
        }

        return types.ToHashSet();
    }

    private static List<PolicyType> ParsePolicyTypes(IEnumerable<string>? names, string presetName) =>
        (names ?? []).Select(name => ParsePolicyType(name, presetName)).ToList();

    private static PolicyType ParsePolicyType(string name, string presetName)
    {
        if (!PolicyRules.TryParseName(name, out var type))
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' has unknown policy '{name}'. Valid values: {string.Join(", ", PolicyRules.ValidNames)}.");
        }

        return type;
    }

    private static void ValidateIndividualFields(Models.SeedPreset preset, string presetName)
    {
        var email = preset.User!.Email;
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' has an invalid user email: '{email}'. " +
                "Expected format: 'name@domain'.");
        }
    }

    private static void ValidateNoOrganizationFields(Models.SeedPreset preset, string presetName)
    {
        var invalidFields = new List<string>();

        if (preset.Roster is not null)
        {
            invalidFields.Add("roster");
        }

        if (preset.Users is not null)
        {
            invalidFields.Add("users");
        }

        if (preset.Groups is not null)
        {
            invalidFields.Add("groups");
        }

        if (preset.Collections is not null)
        {
            invalidFields.Add("collections");
        }

        if (preset.Density is not null)
        {
            invalidFields.Add("density");
        }

        if (preset.AccessShape is not null)
        {
            invalidFields.Add("accessShape");
        }

        if (preset.PersonalCiphers is not null)
        {
            invalidFields.Add("personalCiphers");
        }

        if (preset.CollectionAssignments is { Count: > 0 })
        {
            invalidFields.Add("collectionAssignments");
        }

        if (preset.Policies is not null)
        {
            invalidFields.Add("policies");
        }

        if (preset.DefaultCollections is not null)
        {
            invalidFields.Add("defaultCollections");
        }

        if (preset.Secrets is not null)
        {
            invalidFields.Add("secrets");
        }

        if (preset.SecretsManagerGrants is { Count: > 0 })
        {
            invalidFields.Add("secretsManagerGrants");
        }

        if (invalidFields.Count > 0)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' is an individual user preset but contains " +
                $"organization-only fields: {string.Join(", ", invalidFields)}.");
        }
    }
}
