namespace Bit.Seeder.Pipeline.Presets;

internal sealed class ClaimedDomainsRegistration : IPresetRegistration
{
    void IPresetRegistration.Register(OrganizationPreset preset, RecipeBuilder builder)
    {
        if (preset.Organization.ClaimedDomains is { Count: > 0 } claimedDomains)
        {
            builder.WithOrganizationDomain(claimedDomains);
        }
    }
}
