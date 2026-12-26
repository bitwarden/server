using Bit.Seeder.Models;

namespace Bit.Seeder.Pipeline.Presets;

internal sealed class RosterRegistration : IPresetRegistration
{
    IEnumerable<string> IPresetRegistration.OrganizationOnlyFields(SeedPreset preset)
    {
        if (preset.Roster is not null)
        {
            yield return "roster";
        }
    }

    void IPresetRegistration.Register(OrganizationPreset preset, RecipeBuilder builder)
    {
        if (preset.Blocks.Roster?.Fixture is { } fixture)
        {
            builder.UseRoster(fixture, preset.Reader);
        }

        if (!builder.HasRosterOwner)
        {
            builder.AddOwner();
        }
    }
}
