namespace Bit.Seeder.SecretsManager.Data;

internal enum SecretKind
{
    ConnectionString,
    ApiToken,
    Password,
    JsonDocument,
    KeyMaterial,
    SigningKey,
    ConfigFile,
    TotpSeed,
    ConfigValue
}
