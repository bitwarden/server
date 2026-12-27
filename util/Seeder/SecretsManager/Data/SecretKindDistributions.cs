using Bit.Seeder.Data.Distributions;

namespace Bit.Seeder.SecretsManager.Data;

internal static class SecretKindDistributions
{
    /// <summary>
    /// Assumed shares. Clients encrypt secret contents, so production can't be measured.
    /// </summary>
    internal static Distribution<SecretKind> Realistic { get; } = new(
        (SecretKind.ConnectionString, 0.15),
        (SecretKind.ApiToken, 0.25),
        (SecretKind.Password, 0.15),
        (SecretKind.JsonDocument, 0.08),
        (SecretKind.KeyMaterial, 0.07),
        (SecretKind.SigningKey, 0.05),
        (SecretKind.ConfigFile, 0.03),
        (SecretKind.TotpSeed, 0.02),
        (SecretKind.ConfigValue, 0.20)
    );
}
