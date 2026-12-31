using Bit.Seeder.Pipeline.Presets;
using Bit.Seeder.Services;

namespace Bit.Seeder.Pipeline;

/// <summary>
/// Validates that a preset targets exactly one of organization, individual user or provider,
/// and rejects settings that would build an invalid or silently incomplete recipe.
/// </summary>
internal static class PresetValidator
{
    internal static void Validate(Models.SeedPreset preset, string presetName, ISeedReader reader)
    {
        (string Key, bool IsSet)[] kindBlocks =
        [
            ("organization", preset.Organization is not null),
            ("user", preset.User is not null),
            ("provider", preset.Provider is not null)
        ];
        var setBlocks = kindBlocks.Where(block => block.IsSet).Select(block => $"'{block.Key}'").ToList();

        if (setBlocks.Count != 1)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' must have exactly one of 'organization', 'user' and 'provider', " +
                $"but it has {(setBlocks.Count == 0 ? "none" : string.Join(" and ", setBlocks))}.");
        }

        if (preset.Organization is { } organization)
        {
            var organizationPreset = new OrganizationPreset(presetName, preset, organization, reader);
            foreach (var registration in OrganizationPresetRegistrations.InStepOrder)
            {
                registration.Validate(organizationPreset);
            }
        }
        else if (preset.Provider is not null)
        {
            ValidateOnlyProviderFields(preset, presetName);
        }
        else
        {
            ValidateIndividualFields(preset, presetName);
            ValidateNoOrganizationFields(preset, presetName);
        }
    }

    private static void ValidateOnlyProviderFields(Models.SeedPreset preset, string presetName)
    {
        (string Key, bool IsSet)[] sharedFields =
        [
            ("folders", preset.Folders is not null),
            ("folderNames", preset.FolderNames is not null),
            ("ciphers", preset.Ciphers is not null),
            ("folderAssignments", preset.FolderAssignments is not null),
            ("favoriteAssignments", preset.FavoriteAssignments is not null)
        ];
        var invalidFields = OrganizationPresetRegistrations.InStepOrder
            .SelectMany(registration => registration.OrganizationOnlyFields(preset))
            .Concat(sharedFields.Where(field => field.IsSet).Select(field => field.Key))
            .ToList();

        if (invalidFields.Count > 0)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' is a provider preset, which supports only 'provider' and 'kdfIterations', " +
                $"but it also has: {string.Join(", ", invalidFields)}.");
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
