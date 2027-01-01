using Bit.Seeder.Models;
using Bit.Seeder.Options;
using Bit.Seeder.Pipeline.Presets;
using Bit.Seeder.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Bit.Seeder.Pipeline;

/// <summary>
/// Loads preset fixtures and registers them as recipes on <see cref="IServiceCollection"/>.
/// </summary>
internal static class PresetLoader
{
    /// <summary>
    /// Loads a preset from embedded fixtures and registers its steps as a recipe.
    /// </summary>
    /// <param name="presetName">Preset name without extension (e.g., "dunder-mifflin-full")</param>
    /// <param name="reader">Service for reading embedded seed JSON files</param>
    /// <param name="services">The service collection to register steps in</param>
    /// <param name="stripeBilling">
    /// When set, adds real Stripe test-environment billing. Organization presets only — individual presets
    /// ignore it, and the CLI rejects the combination before reaching here.
    /// </param>
    /// <exception cref="InvalidOperationException">Thrown when the preset is invalid or seeds a provider</exception>
    internal static void RegisterRecipe(
        string presetName,
        ISeedReader reader,
        IServiceCollection services,
        StripeBillingOptions? stripeBilling = null)
    {
        var preset = reader.Read<SeedPreset>($"presets.{presetName}");
        PresetValidator.Validate(preset, presetName, reader);

        if (preset.Provider is not null)
        {
            throw new InvalidOperationException(
                $"Preset '{presetName}' is a provider preset. Use ProviderRecipe instead.");
        }

        if (preset.Organization is { } organization)
        {
            BuildOrganizationRecipe(
                new OrganizationPreset(presetName, preset, organization, reader), services, stripeBilling);
        }
        else
        {
            BuildIndividualRecipe(presetName, preset, services);
        }
    }

    private static void BuildIndividualRecipe(string presetName, SeedPreset preset, IServiceCollection services)
    {
        var builder = services.AddRecipe(presetName);
        var user = preset.User!;
        var domain = user.Email.Split('@')[1];

        builder.CreateIndividualUser(user.Email, user.Premium, user.MaxStorageGb);

        if (preset.FolderNames is { Count: > 0 })
        {
            builder.AddNamedFolders(preset.FolderNames);
        }

        var needsGenerator = preset.Folders == true || preset.Ciphers is { Count: > 0 };

        if (needsGenerator)
        {
            builder.WithGenerator(domain);
        }

        if (preset.Folders == true)
        {
            builder.AddFolders(null);
        }

        if (preset.Ciphers?.Fixture is not null)
        {
            builder.UsePersonalVaultCiphers(preset.Ciphers.Fixture);
            builder.UseCipherAttachments(preset.Ciphers.Fixture, personal: true);
        }
        else if (preset.Ciphers is { Count: > 0 })
        {
            builder.AddPersonalCiphers(preset.Ciphers.Count, repromptEveryNthCipher: preset.Ciphers.RepromptEveryNthCipher);
        }

        if (preset.FolderAssignments is { Count: > 0 })
        {
            builder.CreateCipherFolders(preset.FolderAssignments);
        }

        if (preset.FavoriteAssignments is { Count: > 0 })
        {
            builder.CreateCipherFavorites(preset.FavoriteAssignments);
        }

        builder.Validate();
    }

    private static void BuildOrganizationRecipe(
        OrganizationPreset preset,
        IServiceCollection services,
        StripeBillingOptions? stripeBilling)
    {
        var builder = services.AddRecipe(preset.Name);

        foreach (var registration in OrganizationPresetRegistrations.InStepOrder)
        {
            registration.Register(preset, builder);
        }

        if (stripeBilling is not null)
        {
            builder.WithStripeOrganizationBilling(stripeBilling);
        }

        builder.Validate();
    }
}
