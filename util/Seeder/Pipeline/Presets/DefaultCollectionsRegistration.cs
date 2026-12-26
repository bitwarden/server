using Bit.Core.AdminConsole.Enums;
using Bit.Seeder.Data.Enums;
using Bit.Seeder.Models;

namespace Bit.Seeder.Pipeline.Presets;

internal sealed class DefaultCollectionsRegistration : IPresetRegistration
{
    IEnumerable<string> IPresetRegistration.OrganizationOnlyFields(SeedPreset preset)
    {
        if (preset.DefaultCollections is not null)
        {
            yield return "defaultCollections";
        }
    }

    void IPresetRegistration.Validate(OrganizationPreset preset)
    {
        var defaultCollections = preset.Blocks.DefaultCollections;
        if (defaultCollections is null)
        {
            return;
        }

        if (!preset.EnabledPolicies.Contains(PolicyType.OrganizationDataOwnership))
        {
            throw preset.Rejected(
                "has 'defaultCollections' but doesn't enable organizationDataOwnership, " +
                "the policy that creates default collections. Add it to 'policies.enable'.");
        }

        if (!preset.IsEnterprise)
        {
            throw preset.Rejected(
                $"has 'defaultCollections' on plan '{preset.Organization.PlanType}', which has no My Items. " +
                "Use an enterprise plan.");
        }

        if (defaultCollections.NonEmptyRate is < 0 or > 1)
        {
            throw preset.Rejected(
                $"has 'defaultCollections.nonEmptyRate' {defaultCollections.NonEmptyRate}; " +
                "it must be between 0 and 1.");
        }

        if (defaultCollections.DeletedRate is < 0)
        {
            throw preset.Rejected(
                $"has 'defaultCollections.deletedRate' {defaultCollections.DeletedRate}; " +
                "it must be 0 or more.");
        }

        var tooSmall = (defaultCollections.Largest ?? []).Where(n => n < 1).ToList();
        if (tooSmall.Count > 0)
        {
            throw preset.Rejected(
                $"has 'defaultCollections.largest' entries {string.Join(", ", tooSmall)}; " +
                "every entry must be at least 1.");
        }

        if (defaultCollections.Sizes is { Count: > 0 } sizes && sizes.All(b => b.Weight <= 0))
        {
            throw preset.Rejected(
                "has 'defaultCollections.sizes' with no positive weight. " +
                "Give at least one bucket a weight above 0.");
        }

        // A name check rather than Enum.TryParse, which also accepts numbers and comma-joined names.
        var sizingNames = Enum.GetNames<DefaultCollectionSizing>();
        if (defaultCollections.Sizing is { } sizing && !sizingNames.Contains(sizing, StringComparer.OrdinalIgnoreCase))
        {
            throw preset.Rejected(
                $"has 'defaultCollections.sizing' '{sizing}'; " +
                $"valid values are {string.Join(", ", sizingNames)}.");
        }
    }

    void IPresetRegistration.Register(OrganizationPreset preset, RecipeBuilder builder)
    {
        if (preset.Blocks.DefaultCollections is not { } defaultCollections)
        {
            return;
        }

        builder.AddDefaultCollections(
            defaultCollections,
            DateTime.UtcNow.Date.AddDays(-(defaultCollections.PolicyEnabledDaysAgo ?? 14)),
            seed: preset.Blocks.AccessShape is not null ? preset.ShapeSeed + 2 : 1,
            preset.Density?.CipherTypeDistribution,
            preset.Density?.PersonalCipherDistribution,
            preset.Blocks.PersonalCiphers?.CountPerUser ?? 0,
            defaultCollections.Sizing is { } sizing
                ? Enum.Parse<DefaultCollectionSizing>(sizing, ignoreCase: true)
                : DefaultCollectionSizing.Sampled);
    }
}
