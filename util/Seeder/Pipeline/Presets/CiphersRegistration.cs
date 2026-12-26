using Bit.Seeder.Models;

namespace Bit.Seeder.Pipeline.Presets;

internal sealed class CiphersRegistration : IPresetRegistration
{
    IEnumerable<string> IPresetRegistration.OrganizationOnlyFields(SeedPreset preset)
    {
        if (preset.CollectionAssignments is { Count: > 0 })
        {
            yield return "collectionAssignments";
        }
    }

    void IPresetRegistration.Register(OrganizationPreset preset, RecipeBuilder builder)
    {
        var blocks = preset.Blocks;

        if (blocks.Folders == true || preset.Density?.FolderDistribution is not null)
        {
            builder.AddFolders(preset.Density);
        }

        if (blocks.Ciphers?.Fixture is { } fixture)
        {
            builder.UseCiphers(fixture, skipCollectionAssignment: blocks.CollectionAssignments is { Count: > 0 });
            builder.UseCipherAttachments(fixture, personal: false);
        }
        else if (blocks.Ciphers is { Count: > 0 } ciphers)
        {
            builder.AddCiphers(
                ciphers.Count,
                assignFolders: ciphers.AssignFolders,
                density: preset.Density,
                repromptEveryNthCipher: ciphers.RepromptEveryNthCipher);
        }

        if (blocks.CollectionAssignments is { Count: > 0 } collectionAssignments)
        {
            builder.CreateCipherCollections(collectionAssignments);
        }

        if (blocks.FolderAssignments is { Count: > 0 } folderAssignments)
        {
            builder.CreateCipherFolders(folderAssignments);
        }

        if (blocks.FavoriteAssignments is { Count: > 0 } favoriteAssignments)
        {
            builder.CreateCipherFavorites(favoriteAssignments);
        }
    }
}
