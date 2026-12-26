using Bit.Core.AdminConsole.Enums;
using Bit.Core.Billing.Enums;
using Bit.Core.Enums;
using Bit.Seeder.Data.Distributions;
using Bit.Seeder.Factories;
using Bit.Seeder.Models;
using Bit.Seeder.Options;
using Bit.Seeder.Services;

namespace Bit.Seeder.Pipeline.Presets;

/// <summary>
/// Holds a computed value only when two or more registrations need it.
/// </summary>
internal sealed class OrganizationPreset(
    string name, SeedPreset blocks, SeedPresetOrganization organization, ISeedReader reader)
{
    internal string Name { get; } = name;

    internal SeedPreset Blocks { get; } = blocks;

    internal SeedPresetOrganization Organization { get; } = organization;

    internal ISeedReader Reader { get; } = reader;

    /// <summary>
    /// The effective plan for inline and fixture organizations alike: organization fixtures carry no plan, and a
    /// missing <c>planType</c> means EnterpriseAnnually.
    /// </summary>
    internal PlanType PlanType => PlanFeatures.Parse(Organization.PlanType);

    internal bool IsEnterprise => PlanType is PlanType.EnterpriseAnnually or PlanType.EnterpriseMonthly;

    internal IReadOnlyList<PolicyType> EnabledPolicies => field ??= ParsePolicyTypes(Blocks.Policies?.Enable);

    /// <summary>
    /// Valid only after <see cref="UsersRegistration"/> has rejected negative weights and a mix with no positive weight.
    /// </summary>
    internal Distribution<OrganizationUserStatusType>? StatusMix => field ??= ParseStatusMix(Blocks.Users?.StatusMix);

    internal DensityProfile? Density => field ??= DensityProfileParser.Parse(Blocks.Density);

    internal int ShapeSeed => Blocks.AccessShape?.Seed ?? 1;

    internal SeedOrganization? OrganizationFixture => field ??= Organization.Fixture is { } fixture
        ? Reader.Read<SeedOrganization>($"organizations.{fixture}")
        : null;

    internal List<PolicyType> ParsePolicyTypes(IEnumerable<string>? names) =>
        (names ?? []).Select(ParsePolicyType).ToList();

    internal InvalidOperationException Rejected(string reason) => new($"Preset '{Name}' {reason}");

    private PolicyType ParsePolicyType(string name) =>
        PolicyRules.TryParseName(name, out var type)
            ? type
            : throw Rejected($"has unknown policy '{name}'. Valid values: {string.Join(", ", PolicyRules.ValidNames)}.");

    private static Distribution<OrganizationUserStatusType>? ParseStatusMix(SeedPresetStatusMix? mix)
    {
        if (mix is null)
        {
            return null;
        }

        var total = mix.Confirmed + mix.Invited + mix.Accepted + mix.Revoked;

        return new Distribution<OrganizationUserStatusType>(
            (OrganizationUserStatusType.Confirmed, mix.Confirmed / total),
            (OrganizationUserStatusType.Invited, mix.Invited / total),
            (OrganizationUserStatusType.Accepted, mix.Accepted / total),
            (OrganizationUserStatusType.Revoked, mix.Revoked / total));
    }
}
