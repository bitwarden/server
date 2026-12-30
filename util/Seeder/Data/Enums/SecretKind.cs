namespace Bit.Seeder.Data.Enums;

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
