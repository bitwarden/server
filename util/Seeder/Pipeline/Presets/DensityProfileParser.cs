using Bit.Core.Vault.Enums;
using Bit.Seeder.Data.Distributions;
using Bit.Seeder.Data.Enums;
using Bit.Seeder.Models;
using Bit.Seeder.Options;

namespace Bit.Seeder.Pipeline.Presets;

internal static class DensityProfileParser
{
    internal static DensityProfile? Parse(SeedPresetDensity? preset)
    {
        if (preset is null)
        {
            return null;
        }

        return new DensityProfile
        {
            MembershipShape = ParseEnum(preset.Membership?.Shape, MembershipDistributionShape.Uniform),
            MembershipSkew = preset.Membership?.Skew ?? 0,
            CollectionFanOutMin = preset.CollectionFanOut?.Min ?? 1,
            CollectionFanOutMax = preset.CollectionFanOut?.Max ?? 3,
            FanOutShape = ParseEnum(preset.CollectionFanOut?.Shape, CollectionFanOutShape.Uniform),
            EmptyGroupRate = preset.CollectionFanOut?.EmptyGroupRate ?? 0,
            DirectAccessRatio = preset.DirectAccessRatio ?? 1.0,
            PermissionDistribution = ParsePermissions(preset.Permissions),
            CipherSkew = ParseEnum(preset.CipherAssignment?.Skew, CipherCollectionSkew.Uniform),
            OrphanCipherRate = preset.CipherAssignment?.OrphanRate ?? 0,
            MultiCollectionRate = preset.CipherAssignment?.MultiCollectionRate ?? 0,
            MaxCollectionsPerCipher = preset.CipherAssignment?.MaxCollectionsPerCipher ?? 2,
            UserCollectionMin = preset.UserCollections?.Min ?? 1,
            UserCollectionMax = preset.UserCollections?.Max ?? 3,
            UserCollectionShape = ParseEnum(preset.UserCollections?.Shape, CollectionFanOutShape.Uniform),
            UserCollectionSkew = preset.UserCollections?.Skew ?? 0,
            CipherTypeDistribution = ParseCipherTypes(preset.CipherTypes),
            PersonalCipherDistribution = ParsePersonalCipherDistribution(preset.PersonalCiphers?.Shape),
            FolderDistribution = ParseFolderDistribution(preset.Folders?.Shape),
            ArchivedCipherRate = preset.CipherAssignment?.ArchivedRate ?? 0,
            DeletedCipherRate = preset.CipherAssignment?.DeletedRate ?? 0,
            ArchivedAndDeletedOverlapRate = preset.CipherAssignment?.ArchivedAndDeletedOverlapRate ?? 0,
            MaxArchivedCiphers = preset.CipherAssignment?.MaxArchivedCiphers ?? 50,
            MaxDeletedCiphers = preset.CipherAssignment?.MaxDeletedCiphers ?? 25
        };
    }

    private static Distribution<PermissionWeight> ParsePermissions(SeedPresetPermissions? permissions)
    {
        if (permissions is null)
        {
            return PermissionDistributions.Enterprise;
        }

        var readOnly = permissions.ReadOnly ?? 0;
        var readWrite = permissions.ReadWrite ?? 0;
        var manage = permissions.Manage ?? 0;
        var hidePasswords = permissions.HidePasswords ?? 0;

        if (readOnly + readWrite + manage + hidePasswords < 0.001)
        {
            return PermissionDistributions.Enterprise;
        }

        return new Distribution<PermissionWeight>(
            (PermissionWeight.ReadOnly, readOnly),
            (PermissionWeight.ReadWrite, readWrite),
            (PermissionWeight.Manage, manage),
            (PermissionWeight.HidePasswords, hidePasswords));
    }

    private static Distribution<CipherType>? ParseCipherTypes(SeedPresetCipherTypes? cipherTypes)
    {
        if (cipherTypes is null)
        {
            return null;
        }

        if (cipherTypes.Preset is not null)
        {
            return cipherTypes.Preset.ToLowerInvariant() switch
            {
                "realistic" => CipherTypeDistributions.Realistic,
                "loginonly" => CipherTypeDistributions.LoginOnly,
                "documentationheavy" => CipherTypeDistributions.DocumentationHeavy,
                "developerfocused" => CipherTypeDistributions.DeveloperFocused,
                "alltypes" => CipherTypeDistributions.AllTypes,
                _ => throw new InvalidOperationException(
                    $"Unknown cipher type preset '{cipherTypes.Preset}'. Valid values: realistic, loginOnly, documentationHeavy, developerFocused, allTypes.")
            };
        }

        var login = cipherTypes.Login ?? 0;
        var secureNote = cipherTypes.SecureNote ?? 0;
        var card = cipherTypes.Card ?? 0;
        var identity = cipherTypes.Identity ?? 0;
        var sshKey = cipherTypes.SshKey ?? 0;
        var bankAccount = cipherTypes.BankAccount ?? 0;
        var driversLicense = cipherTypes.DriversLicense ?? 0;
        var passport = cipherTypes.Passport ?? 0;

        // Orphaned ciphers come from the highest indices, so the newer types follow Login to stay in collections
        return new Distribution<CipherType>(
            (CipherType.Login, login),
            (CipherType.BankAccount, bankAccount),
            (CipherType.DriversLicense, driversLicense),
            (CipherType.Passport, passport),
            (CipherType.SecureNote, secureNote),
            (CipherType.Card, card),
            (CipherType.Identity, identity),
            (CipherType.SSHKey, sshKey));
    }

    private static Distribution<(int Min, int Max)>? ParsePersonalCipherDistribution(string? shape)
    {
        if (shape is null)
        {
            return null;
        }

        return shape.ToLowerInvariant() switch
        {
            "realistic" => PersonalCipherDistributions.Realistic,
            "lightusage" => PersonalCipherDistributions.LightUsage,
            "heavyusage" => PersonalCipherDistributions.HeavyUsage,
            "pendingmigration" => PersonalCipherDistributions.PendingMigration,
            _ => throw new InvalidOperationException(
                $"Unknown personal cipher distribution '{shape}'. Valid values: realistic, lightUsage, heavyUsage, pendingMigration.")
        };
    }

    private static Distribution<(int Min, int Max)>? ParseFolderDistribution(string? shape)
    {
        if (shape is null)
        {
            return null;
        }

        return shape.ToLowerInvariant() switch
        {
            "realistic" => FolderCountDistributions.Realistic,
            "enterprise" => FolderCountDistributions.Enterprise,
            "minimal" => FolderCountDistributions.Minimal,
            _ => throw new InvalidOperationException(
                $"Unknown folder distribution '{shape}'. Valid values: realistic, enterprise, minimal.")
        };
    }

    private static T ParseEnum<T>(string? value, T defaultValue) where T : struct, Enum
    {
        if (value is null)
        {
            return defaultValue;
        }

        if (!Enum.TryParse<T>(value, ignoreCase: true, out var result))
        {
            var valid = string.Join(", ", Enum.GetNames<T>());
            throw new InvalidOperationException(
                $"Unknown {typeof(T).Name} '{value}'. Valid values: {valid}.");
        }

        return result;
    }
}
