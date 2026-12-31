using Bit.Seeder.Models;

namespace Bit.Seeder.Pipeline.Presets;

internal interface IPresetRegistration
{
    IEnumerable<string> OrganizationOnlyFields(SeedPreset preset) => [];

    void Validate(OrganizationPreset preset)
    {
    }

    void Register(OrganizationPreset preset, RecipeBuilder builder);
}
