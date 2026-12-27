using Bit.Seeder.Models;
using Bit.Seeder.SecretsManager.Factories;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.SecretsManager.Factories;

public class SecretComposerTests
{
    private const int _seed = 42;

    private static readonly string[] _realTokenPrefixes = ["AKIA", "ghp_", "sk_live_", "xox", "AIza", "glpat-", "tok_"];

    private readonly SeedSecretCatalog _composed = SecretComposer.Compose(_seed, count: 200, projects: 12);

    [Fact]
    public void Compose_FixedSeed_ReturnsExactSecret() =>
        Assert.Equal(
            new SeedSecret
            {
                Key = "BAIDU_CLIENT_SECRET",
                Value = "fake_7o0o264gpxccy3epfklypi9snr4r39ljEXAMPLE",
                Note = "Do not use for production changes without a ticket.",
                Project = "payments-api (staging)"
            },
            _composed.Secrets[38]);

    [Fact]
    public void Compose_NineSecrets_CoversEveryKind() =>
        Assert.Equal(
            [
                "CUSTOMERS_REDIS_URL",
                "LIVERPOOL_API_KEY",
                "REPLICATION_PASSWORD",
                "OAUTH_CLIENTS_JSON",
                "SAML_SIGNING_PRIVATE_KEY",
                "WEBHOOK_SIGNING_KEY",
                "PROXY_CONFIG_FILE",
                "LINIO_TOTP_SEED",
                "FEATURE_NEW_CHECKOUT"
            ],
            SecretComposer.Compose(_seed, count: 9, projects: 12).Secrets.Select(s => s.Key));

    [Fact]
    public void Compose_Counts_CreatesThatManyWithEveryTwentiethSecretInNoProject()
    {
        Assert.Equal(12, _composed.Projects.Count);
        Assert.Equal(200, _composed.Secrets.Count);
        Assert.Equal(
            [19, 39, 59, 79, 99, 119, 139, 159, 179, 199],
            Enumerable.Range(0, 200).Where(i => _composed.Secrets[i].Project is null));
    }

    [Fact]
    public void Compose_ServiceEnvironments_ShareKeyWithDifferentValues()
    {
        var secrets = _composed.Secrets.Where(s => s.Key == "SINGTEL_ACCESS_TOKEN").ToList();

        Assert.Equal(
            ["identity-api (production)", "identity-api (staging)", "identity-api (development)"],
            secrets.Select(s => s.Project));
        Assert.Equal(3, secrets.Select(s => s.Value).Distinct().Count());
    }

    [Theory]
    [InlineData(12)]
    [InlineData(0)]
    public void Compose_ManySecrets_KeysAreUniquePosixNamesWithinEachProject(int projects)
    {
        var secrets = SecretComposer.Compose(_seed, count: 600, projects).Secrets;

        Assert.Equal(600, secrets.Select(s => (s.Project, s.Key)).Distinct().Count());
        Assert.All(secrets, s => Assert.Matches("^[a-zA-Z_][a-zA-Z0-9_]*$", s.Key));
    }

    [Fact]
    public void Compose_ManySecrets_StayWithinClientLengthLimits() =>
        Assert.All(_composed.Secrets, s =>
        {
            Assert.InRange(s.Key.Length, 1, 500);
            Assert.InRange(s.Value.Length, 1, 25_000);
            Assert.InRange(s.Note?.Length ?? 0, 0, 7_000);
        });

    [Fact]
    public void Compose_ManySecrets_NoValueStartsWithARealTokenPrefix() =>
        Assert.All(_composed.Secrets, s =>
            Assert.DoesNotContain(_realTokenPrefixes, prefix => s.Value.StartsWith(prefix, StringComparison.Ordinal)));
}
