using System.Security.Cryptography;
using System.Text;
using Bit.Seeder.Data.Enums;
using Bit.Seeder.Data.Generators;
using Bit.Seeder.Options;

namespace Bit.Seeder.Data;

/// <summary>
/// Centralized context for all data generators in a seeding operation.
/// Lazy-initializes generators on first access to avoid creating unused instances.
/// </summary>
internal sealed class GeneratorContext
{
    private readonly GeographicRegion _region;

    private readonly OrganizationVaultOptions _options;

    private GeneratorContext(int seed, GeographicRegion region, OrganizationVaultOptions options)
    {
        Seed = seed;
        _region = region;
        _options = options;
    }

    /// <summary>
    /// Creates a GeneratorContext from vault options, deriving seed from domain if not specified.
    /// </summary>
    internal static GeneratorContext FromOptions(OrganizationVaultOptions options)
    {
        var seed = options.Seed ?? DeriveStableSeed(options.Domain);
        var region = options.Region ?? GeographicRegion.Global;
        return new GeneratorContext(seed, region, options);
    }

    /// <summary>
    /// Derives a stable 32-bit seed from a domain string using SHA256.
    /// Same input always produces same output for deterministic generation.
    /// </summary>
    private static int DeriveStableSeed(string domain)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(domain));
        return BitConverter.ToInt32(bytes, 0);
    }

    /// <summary>
    /// The seed used for deterministic generation. Exposed for distribution calculations.
    /// </summary>
    internal int Seed { get; }

    internal CipherUsernameGenerator Username => field ??= new CipherUsernameGenerator(
        Seed,
        _options.UsernameDistribution,
        _region,
        _options.UsernamePattern);

    internal FolderNameGenerator Folder => field ??= new FolderNameGenerator(Seed);

    internal CardDataGenerator Card => field ??= new CardDataGenerator(Seed, _region);

    internal IdentityDataGenerator Identity => field ??= new IdentityDataGenerator(Seed, _region);

    internal SecureNoteDataGenerator SecureNote => field ??= new SecureNoteDataGenerator(Seed);

    internal UniquePasswordGenerator UniquePassword => field ??= new UniquePasswordGenerator(Seed);

    internal LoginNotesGenerator LoginNotes => field ??= new LoginNotesGenerator(Seed);

    internal CustomFieldGenerator CustomField => field ??= new CustomFieldGenerator(Seed);

    internal TotpSecretGenerator TotpSecret => field ??= new TotpSecretGenerator(Seed);

    internal BankAccountDataGenerator BankAccount => field ??= new BankAccountDataGenerator(Seed, _region);

    internal DriversLicenseDataGenerator DriversLicense => field ??= new DriversLicenseDataGenerator(Seed, _region);

    internal PassportDataGenerator Passport => field ??= new PassportDataGenerator(Seed, _region);

    internal void InitializeGenerators() =>
        _ = (Username, Card, Identity, SecureNote, UniquePassword, LoginNotes, CustomField, TotpSecret, Folder, BankAccount, DriversLicense, Passport);
}
