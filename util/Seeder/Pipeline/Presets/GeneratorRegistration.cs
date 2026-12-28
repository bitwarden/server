namespace Bit.Seeder.Pipeline.Presets;

/// <summary>
/// A new block that generates data must be added to the condition here.
/// </summary>
internal sealed class GeneratorRegistration : IPresetRegistration
{
    void IPresetRegistration.Register(OrganizationPreset preset, RecipeBuilder builder)
    {
        // The preset's domain wins here; the Secrets Manager seat check uses the fixture's, as CreateOrganizationStep does.
        var domain = preset.Organization.Domain ?? preset.OrganizationFixture?.Domain;
        var blocks = preset.Blocks;

        if (domain is not null && (
            blocks.Ciphers?.Count > 0 ||
            blocks.PersonalCiphers?.CountPerUser > 0 ||
            blocks.Folders == true ||
            blocks.DefaultCollections is not null ||
            blocks.Secrets is { Fixture: null } ||
            preset.Density?.FolderDistribution is not null ||
            preset.Density?.PersonalCipherDistribution is not null))
        {
            builder.WithGenerator(domain);
        }
    }
}
