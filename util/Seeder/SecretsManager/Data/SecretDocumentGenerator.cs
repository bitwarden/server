using System.Globalization;
using System.Text;
using Bogus;

namespace Bit.Seeder.SecretsManager.Data;

internal static class SecretDocumentGenerator
{
    private const int _jsonMinLength = 1_000;

    private const int _jsonMaxLength = 20_000;

    private const int _configFileMinLength = 500;

    private const int _configFileMaxLength = 8_000;

    private const int _pemLineBytes = 48;

    private const int _rsa2048PemLines = 25;

    private const int _rsa4096PemLines = 50;

    private static readonly string[] _jsonKeys =
    [
        "SERVICE_ACCOUNT_JSON",
        "OAUTH_CLIENTS_JSON",
        "PARTNER_CREDENTIALS_JSON",
        "TENANT_CREDENTIALS_JSON",
        "WEBHOOK_ENDPOINTS_JSON"
    ];

    private static readonly string[] _pemKeys =
    [
        "TLS_PRIVATE_KEY",
        "SAML_SIGNING_PRIVATE_KEY",
        "SSH_DEPLOY_PRIVATE_KEY",
        "CODE_SIGNING_PRIVATE_KEY",
        "MTLS_CLIENT_PRIVATE_KEY"
    ];

    private static readonly string[] _configFileKeys =
    [
        "APP_CONFIG_FILE",
        "WORKER_CONFIG_FILE",
        "PROXY_CONFIG_FILE",
        "BACKUP_CONFIG_FILE",
        "REPLICATION_CONFIG_FILE"
    ];

    internal static (string Key, string Value) GenerateJsonDocument(Randomizer names, Randomizer values)
    {
        var key = names.ArrayElement(_jsonKeys);
        var targetLength = values.Int(_jsonMinLength, _jsonMaxLength);

        var json = new StringBuilder("{\n  \"version\": 1,\n  \"credentials\": [");
        for (var entry = 0; json.Length < targetLength; entry++)
        {
            json.Append(entry == 0 ? "\n" : ",\n")
                .Append("    {\n")
                .Append(CultureInfo.InvariantCulture, $"      \"clientId\": \"{values.Guid()}\",\n")
                .Append(CultureInfo.InvariantCulture, $"      \"clientSecret\": \"{SecretTextGenerator.FakeToken(values)}\",\n")
                .Append(CultureInfo.InvariantCulture, $"      \"tokenUri\": \"https://auth-{values.Hexadecimal(6, prefix: "")}.example/oauth/token\"\n")
                .Append("    }");
        }

        return (key, json.Append("\n  ]\n}").ToString());
    }

    internal static (string Key, string Value) GenerateKeyMaterial(Randomizer names, Randomizer values)
    {
        var key = names.ArrayElement(_pemKeys);
        var lines = Enumerable.Range(0, values.ArrayElement([_rsa2048PemLines, _rsa4096PemLines]))
            .Select(_ => Convert.ToBase64String(values.Bytes(_pemLineBytes)));

        return (key, string.Join('\n',
            ["-----BEGIN FAKE RSA PRIVATE KEY-----", .. lines, "-----END FAKE RSA PRIVATE KEY-----"]));
    }

    internal static (string Key, string Value) GenerateConfigFile(Randomizer names, Randomizer values)
    {
        var key = names.ArrayElement(_configFileKeys);
        var targetLength = values.Int(_configFileMinLength, _configFileMaxLength);

        var ini = new StringBuilder();
        for (var section = 1; ini.Length < targetLength; section++)
        {
            ini.Append(CultureInfo.InvariantCulture, $"[upstream.{section}]\n")
                .Append(CultureInfo.InvariantCulture, $"host = node-{values.Hexadecimal(6, prefix: "")}.example\n")
                .Append(CultureInfo.InvariantCulture, $"port = {values.Int(1_024, 65_535)}\n")
                .Append(CultureInfo.InvariantCulture, $"username = svc_{values.AlphaNumeric(6)}\n")
                .Append(CultureInfo.InvariantCulture, $"password = {values.AlphaNumeric(24)}\n\n");
        }

        return (key, ini.ToString().TrimEnd());
    }
}
