using Bit.Seeder.Data.Distributions;
using Bit.Seeder.Models;

namespace Bit.Seeder.Pipeline.Presets;

internal sealed class AccessRegistration : IPresetRegistration
{
    IEnumerable<string> IPresetRegistration.OrganizationOnlyFields(SeedPreset preset)
    {
        if (preset.Groups is not null)
        {
            yield return "groups";
        }

        if (preset.Collections is not null)
        {
            yield return "collections";
        }

        if (preset.Density is not null)
        {
            yield return "density";
        }

        if (preset.AccessShape is not null)
        {
            yield return "accessShape";
        }
    }

    /// <summary>
    /// The density settings not rejected here still apply with an <c>accessShape</c>: cipher types, permissions, the
    /// orphan/archive/delete rates, personal ciphers and folders.
    /// </summary>
    void IPresetRegistration.Validate(OrganizationPreset preset)
    {
        var blocks = preset.Blocks;
        var shape = blocks.AccessShape;
        if (shape is null)
        {
            return;
        }

        if (blocks.Groups is not null && shape.Groups is null)
        {
            throw preset.Rejected(
                "has 'groups' and 'accessShape' but no 'accessShape.groups'. " +
                "Add an 'accessShape.groups' block, or drop 'accessShape' to use density groups.");
        }

        if (blocks.Roster is not null && blocks.Collections is not null)
        {
            throw preset.Rejected(
                "has 'roster' and 'accessShape' with 'collections'. " +
                "The roster's collections are registered first, so the shaped collection sizes would land on the " +
                "wrong collections; remove 'roster' or 'collections'.");
        }

        var density = blocks.Density;
        var ignored = new List<string>();
        if (density?.Membership is not null)
        {
            ignored.Add("density.membership");
        }
        if (density?.CollectionFanOut is not null)
        {
            ignored.Add("density.collectionFanOut");
        }
        if (density?.DirectAccessRatio is not null)
        {
            ignored.Add("density.directAccessRatio");
        }
        if (density?.UserCollections is not null)
        {
            ignored.Add("density.userCollections");
        }
        if (density?.CipherAssignment?.Skew is not null)
        {
            ignored.Add("density.cipherAssignment.skew");
        }
        if (density?.CipherAssignment?.MultiCollectionRate is not null)
        {
            ignored.Add("density.cipherAssignment.multiCollectionRate");
        }
        if (density?.CipherAssignment?.MaxCollectionsPerCipher is not null)
        {
            ignored.Add("density.cipherAssignment.maxCollectionsPerCipher");
        }

        if (ignored.Count > 0)
        {
            throw preset.Rejected(
                $"uses 'accessShape', which replaces {string.Join(", ", ignored)}. " +
                "Remove them, or set the equivalent under 'accessShape'.");
        }

        ValidateTopLevelBlocks(preset, shape);
        ValidateShapeValues(preset, shape);
        ValidateTotalAssignments(preset, shape);
    }

    void IPresetRegistration.Register(OrganizationPreset preset, RecipeBuilder builder)
    {
        var shape = preset.Blocks.AccessShape;

        if (preset.Blocks.Groups is { } groups)
        {
            if (shape?.Groups is not null)
            {
                builder.AddShapedGroups(groups.Count, shape, preset.ShapeSeed);
            }
            else
            {
                builder.AddGroups(groups.Count, preset.Density);
            }
        }

        if (preset.Blocks.Collections is { } collections)
        {
            if (shape is not null)
            {
                builder.AddShapedCollections(collections.Count, shape,
                    preset.Density?.PermissionDistribution ?? PermissionDistributions.Enterprise, preset.ShapeSeed);
            }
            else
            {
                builder.AddCollections(collections.Count, preset.Density);
            }
        }
    }

    private static void ValidateTopLevelBlocks(OrganizationPreset preset, SeedPresetAccessShape shape)
    {
        var blocks = preset.Blocks;

        if (blocks.Collections is null)
        {
            var ignored = new List<string>();
            if (shape.Collections is not null)
            {
                ignored.Add("'accessShape.collections'");
            }
            if (shape.GroupGrants is not null)
            {
                ignored.Add("'accessShape.groupGrants'");
            }
            if (shape.DirectGrants is not null)
            {
                ignored.Add("'accessShape.directGrants'");
            }
            if (shape.InactiveAccessRate > 0)
            {
                ignored.Add("'accessShape.inactiveAccessRate'");
            }

            if (ignored.Count > 0)
            {
                throw preset.Rejected(
                    $"has {string.Join(", ", ignored)} but no 'collections', so no shaped " +
                    "collections are created and they would be ignored. Add 'collections.count', or remove them.");
            }
        }

        if (blocks.Groups is null)
        {
            var ignored = new List<string>();
            if (shape.Groups is not null)
            {
                ignored.Add("'accessShape.groups'");
            }
            if (shape.GroupGrants is not null)
            {
                ignored.Add("'accessShape.groupGrants'");
            }

            if (ignored.Count > 0)
            {
                throw preset.Rejected(
                    $"has {string.Join(", ", ignored)} but no 'groups', so no groups are " +
                    "created. Add 'groups.count', or remove them.");
            }
        }

        if (blocks.Collections is not null && blocks.Ciphers is not { Fixture: null, Count: > 0 })
        {
            throw preset.Rejected(
                "has 'accessShape' with 'collections' but no generated ciphers, so the shaped " +
                "collections would stay empty. Set 'ciphers.count' above 0, without 'ciphers.fixture'.");
        }
    }

    /// <summary>
    /// The schema already limits these values, but deserialization accepts them.
    /// </summary>
    private static void ValidateShapeValues(OrganizationPreset preset, SeedPresetAccessShape shape)
    {
        var emptySizes = new List<string>();
        if (shape.Collections?.Sizes is { Count: 0 })
        {
            emptySizes.Add("'accessShape.collections.sizes'");
        }
        if (shape.Groups?.Sizes is { Count: 0 })
        {
            emptySizes.Add("'accessShape.groups.sizes'");
        }

        if (emptySizes.Count > 0)
        {
            throw preset.Rejected(
                $"has an empty {string.Join(" and ", emptySizes)}. " +
                "Give each at least one bucket, or remove it.");
        }

        if (shape.Departments?.Locality is < 0 or > 1)
        {
            throw preset.Rejected(
                $"has 'accessShape.departments.locality' {shape.Departments.Locality}; " +
                "it must be between 0 and 1.");
        }

        if (shape.GroupGrants?.WideGroups?.MaxMembers is < 1)
        {
            throw preset.Rejected(
                "has 'accessShape.groupGrants.wideGroups.maxMembers' " +
                $"{shape.GroupGrants.WideGroups.MaxMembers}; it must be at least 1.");
        }
    }

    /// <summary>
    /// The orphan count uses the same formula as <c>GenerateCiphersStep</c>.
    /// </summary>
    private static void ValidateTotalAssignments(OrganizationPreset preset, SeedPresetAccessShape shape)
    {
        // ValidateTopLevelBlocks has already required ciphers
        if (shape.Collections?.TotalAssignments is not { } totalAssignments || preset.Blocks.Ciphers is not { } ciphers)
        {
            return;
        }

        var hotItems = (shape.GroupGrants?.HotCollections ?? []).Sum();
        if (totalAssignments < hotItems)
        {
            throw preset.Rejected(
                $"has 'accessShape.collections.totalAssignments' {totalAssignments}, below the " +
                $"{hotItems} items in 'accessShape.groupGrants.hotCollections'. Raise it to at least {hotItems}.");
        }

        var assigned = ciphers.Count - (int)(ciphers.Count * (preset.Blocks.Density?.CipherAssignment?.OrphanRate ?? 0));
        var maxPerCipher = shape.Collections.MaxCollectionsPerCipher ?? 1;
        var capacity = (long)assigned * maxPerCipher;
        if (capacity < totalAssignments * (1 - ShapeTargets.Tolerance))
        {
            throw preset.Rejected(
                $"has 'accessShape.collections.totalAssignments' {totalAssignments}, but " +
                $"{assigned} non-orphan ciphers with 'maxCollectionsPerCipher' {maxPerCipher} fill at most {capacity}. " +
                "Raise 'accessShape.collections.maxCollectionsPerCipher' (default 1) or 'ciphers.count', " +
                "lower 'density.cipherAssignment.orphanRate', or lower 'totalAssignments'.");
        }
    }
}
