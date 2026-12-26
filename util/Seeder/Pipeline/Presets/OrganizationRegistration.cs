using Bit.Seeder.Models;
using Bit.Seeder.Options;

namespace Bit.Seeder.Pipeline.Presets;

internal sealed class OrganizationRegistration : IPresetRegistration
{
    void IPresetRegistration.Register(OrganizationPreset preset, RecipeBuilder builder)
    {
        var org = preset.Organization;

        if (org.Fixture is not null)
        {
            builder.UseOrganization(org.Fixture, org.PlanType, org.Seats, ToOverrides(org));
        }
        else if (org.Name is not null && org.Domain is not null)
        {
            builder.CreateOrganization(org.Name, org.Domain, org.Seats, preset.PlanType, ToOverrides(org));
        }

        builder.AddOrganizationApiKey();
    }

    private static OrganizationOverrides ToOverrides(SeedPresetOrganization org) => new()
    {
        UseAutomaticUserConfirmation = org.UseAutomaticUserConfirmation,
        AllowAdminAccessToAllCollectionItems = org.AllowAdminAccessToAllCollectionItems,
        LimitItemDeletion = org.LimitItemDeletion,
        LimitCollectionCreation = org.LimitCollectionCreation,
        LimitCollectionDeletion = org.LimitCollectionDeletion,
        UsePam = org.UsePam,
        SecretsManager = ToSecretsManagerOptions(org.SecretsManager)
    };

    private static SecretsManagerOptions? ToSecretsManagerOptions(SeedPresetSecretsManager? block) =>
        block is null
            ? null
            : new SecretsManagerOptions { Seats = block.Seats, MachineAccountLimit = block.MachineAccountLimit };
}
