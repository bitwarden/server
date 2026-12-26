using Bit.Seeder.Models;

namespace Bit.Seeder.Pipeline.Presets;

internal sealed class PersonalCiphersRegistration : IPresetRegistration
{
    IEnumerable<string> IPresetRegistration.OrganizationOnlyFields(SeedPreset preset)
    {
        if (preset.PersonalCiphers is not null)
        {
            yield return "personalCiphers";
        }
    }

    void IPresetRegistration.Register(OrganizationPreset preset, RecipeBuilder builder)
    {
        if (preset.Blocks.PersonalCiphers is { CountPerUser: > 0 } personalCiphers)
        {
            builder.AddPersonalCiphers(
                personalCiphers.CountPerUser,
                density: preset.Density,
                repromptEveryNthCipher: personalCiphers.RepromptEveryNthCipher);
        }
        else if (preset.Density?.PersonalCipherDistribution is not null)
        {
            builder.AddPersonalCiphers(0, density: preset.Density);
        }
    }
}
