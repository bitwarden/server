using System.Globalization;
using Bit.Seeder.Data.Enums;
using Bit.Seeder.Data.Generators;
using Bit.Seeder.Data.Static;
using Bogus;

namespace Bit.Seeder.SecretsManager.Data;

/// <summary>
/// Keys and values are drawn from separate randomizers so that one key can have a different value in each environment.
/// </summary>
internal static class SecretTextGenerator
{
    private static readonly (string Suffix, string Scheme, int Port)[] _databases =
    [
        ("DATABASE_URL", "postgresql", 5432),
        ("MYSQL_URL", "mysql", 3306),
        ("REDIS_URL", "rediss", 6379),
        ("MONGODB_URI", "mongodb", 27017),
        ("AMQP_URL", "amqps", 5671)
    ];

    private static readonly string[] _datasets =
    [
        "orders", "customers", "sessions", "inventory", "reporting", "audit", "catalog", "invoices"
    ];

    private static readonly string[] _tokenSuffixes = ["API_KEY", "API_TOKEN", "ACCESS_TOKEN", "CLIENT_SECRET"];

    // Skips 1mg and 99app because an environment variable name can't start with a digit.
    private static readonly string[] _vendors = Companies.All
        .Select(c => c.Domain.Split('.')[0])
        .Where(label => char.IsAsciiLetter(label[0]))
        .ToArray();

    private static readonly string[] _accounts =
    [
        "ADMIN", "SMTP", "LDAP_BIND", "BACKUP", "SFTP", "REPLICATION", "DEPLOY", "MONITORING", "KEYSTORE", "REGISTRY"
    ];

    private static readonly string[] _signingKeys =
    [
        "JWT_SIGNING_KEY",
        "COOKIE_ENCRYPTION_KEY",
        "WEBHOOK_SIGNING_KEY",
        "SESSION_SIGNING_KEY",
        "FIELD_ENCRYPTION_KEY",
        "BACKUP_ENCRYPTION_KEY"
    ];

    private static readonly (string Key, Func<Randomizer, string> Value)[] _settings =
    [
        ("LOG_LEVEL", r => r.ArrayElement(["debug", "info", "warning", "error"])),
        ("REQUEST_TIMEOUT_SECONDS", r => Number(r, 5, 120)),
        ("CACHE_TTL_SECONDS", r => Number(r, 30, 3_600)),
        ("MAX_UPLOAD_MB", r => Number(r, 5, 500)),
        ("WORKER_CONCURRENCY", r => Number(r, 1, 64)),
        ("RATE_LIMIT_PER_MINUTE", r => Number(r, 60, 6_000)),
        ("FEATURE_NEW_CHECKOUT", r => r.Bool() ? "true" : "false"),
        ("PUBLIC_BASE_URL", r => $"https://{Host(r, "app")}"),
        ("SMTP_HOST", r => Host(r, "smtp")),
        ("ALERT_EMAIL", r => $"oncall@{Host(r, "alerts")}"),
        ("STORAGE_BUCKET", r => $"uploads-{r.AlphaNumeric(8)}"),
        ("OTEL_EXPORTER_ENDPOINT", r => $"https://{Host(r, "otel")}:4317")
    ];

    internal static (string Key, string Value) GenerateConnectionString(Randomizer names, Randomizer values)
    {
        var (suffix, scheme, port) = names.ArrayElement(_databases);
        var dataset = names.ArrayElement(_datasets);

        return ($"{dataset.ToUpperInvariant()}_{suffix}",
            $"{scheme}://{dataset}_app:{values.AlphaNumeric(24)}@{Host(values, dataset)}:{port}/{dataset}");
    }

    internal static (string Key, string Value) GenerateApiToken(Randomizer names, Randomizer values) =>
        ($"{VendorKey(names)}_{names.ArrayElement(_tokenSuffixes)}", FakeToken(values));

    internal static (string Key, string Value) GeneratePassword(Randomizer names, Randomizer values) =>
        ($"{names.ArrayElement(_accounts)}_PASSWORD",
            new UniquePasswordGenerator(values.Int()).GenerateByIndex(0, PasswordStrength.VeryStrong));

    internal static (string Key, string Value) GenerateSigningKey(Randomizer names, Randomizer values) =>
        (names.ArrayElement(_signingKeys), Convert.ToBase64String(values.Bytes(values.Bool() ? 32 : 64)));

    internal static (string Key, string Value) GenerateTotpSeed(Randomizer names, Randomizer values) =>
        ($"{VendorKey(names)}_TOTP_SEED", new TotpSecretGenerator(values.Int()).GenerateByIndex(0));

    internal static (string Key, string Value) GenerateConfigValue(Randomizer names, Randomizer values)
    {
        var (key, value) = names.ArrayElement(_settings);
        return (key, value(values));
    }

    internal static string FakeToken(Randomizer values) => $"fake_{values.AlphaNumeric(32)}EXAMPLE";

    private static string VendorKey(Randomizer names) =>
        names.ArrayElement(_vendors).ToUpperInvariant().Replace('-', '_');

    private static string Host(Randomizer values, string name) => $"{name}-{values.Hexadecimal(6, prefix: "")}.example";

    private static string Number(Randomizer values, int min, int max) =>
        values.Int(min, max).ToString(CultureInfo.InvariantCulture);
}
