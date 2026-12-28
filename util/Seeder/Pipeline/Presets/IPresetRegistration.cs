using Bit.Seeder.Models;

namespace Bit.Seeder.Pipeline.Presets;

internal interface IPresetRegistration
{
    /// <summary>
    /// Returns the JSON keys the preset sets that an individual preset can't have.
    /// </summary>
    IEnumerable<string> OrganizationOnlyFields(SeedPreset preset) => [];

    void Validate(OrganizationPreset preset)
    {
    }

    void Register(OrganizationPreset preset, RecipeBuilder builder);
}
