using Bit.Seeder.Pipeline.Presets;
using Bit.Seeder.Services;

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

        if (preset.Organization is { } organization)
        {
            var organizationPreset = new OrganizationPreset(presetName, preset, organization, reader);
            foreach (var registration in OrganizationPresetRegistrations.InStepOrder)
            {
                registration.Validate(organizationPreset);
            }
        }
        else
        {
            ValidateIndividualFields(preset, presetName);
            ValidateNoOrganizationFields(preset, presetName);
        }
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
        var invalidFields = OrganizationPresetRegistrations.InStepOrder
            .SelectMany(registration => registration.OrganizationOnlyFields(preset))
            .ToList();

        if (invalidFields.Count > 0)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' is an individual user preset but contains " +
                $"organization-only fields: {string.Join(", ", invalidFields)}.");
        }
    }
}
