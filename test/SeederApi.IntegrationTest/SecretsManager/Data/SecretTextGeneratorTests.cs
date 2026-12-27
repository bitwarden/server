using Bit.Seeder.SecretsManager.Data;
using Bogus;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.SecretsManager.Data;

public class SecretTextGeneratorTests
{
    private readonly Randomizer _names = new(1);
    private readonly Randomizer _values = new(2);

    [Fact]
    public void GenerateConnectionString_FixedSeeds_ReturnsExactSecret() =>
        Assert.Equal(
            ("ORDERS_MYSQL_URL", "mysql://orders_app:re5z3bsg80r10idap8q32cbq@orders-edae1b.example:3306/orders"),
            SecretTextGenerator.GenerateConnectionString(_names, _values));

    [Fact]
    public void GenerateApiToken_FixedSeeds_ReturnsExactSecret() =>
        Assert.Equal(
            ("INDIGO_API_KEY", "fake_re5z3bsg80r10idap8q32cbqwtnx3oxzEXAMPLE"),
            SecretTextGenerator.GenerateApiToken(_names, _values));

    [Fact]
    public void GeneratePassword_FixedSeeds_ReturnsExactSecret() =>
        Assert.Equal(
            ("LDAP_BIND_PASSWORD", "q#RKUXYZXvDqXUtQ@DuqRS"),
            SecretTextGenerator.GeneratePassword(_names, _values));

    [Fact]
    public void GenerateSigningKey_FixedSeeds_ReturnsExactSecret() =>
        Assert.Equal(
            ("COOKIE_ENCRYPTION_KEY", "k8aVJLnjb3w4mLfdIAvBFh7sLvC9FkbyqeaTbGJpM++FWrkKU7D1qEeBL/9yvGUrrlKHUB24tH1/o3rSTwMZzg=="),
            SecretTextGenerator.GenerateSigningKey(_names, _values));

    [Fact]
    public void GenerateTotpSeed_FixedSeeds_ReturnsExactSecret() =>
        Assert.Equal(
            ("INDIGO_TOTP_SEED", "7IXUPKJSHSSTXQPDJNGMYSA5S7HJ5VDU"),
            SecretTextGenerator.GenerateTotpSeed(_names, _values));

    [Fact]
    public void GenerateConfigValue_FixedSeeds_ReturnsExactSecret() =>
        Assert.Equal(
            ("CACHE_TTL_SECONDS", "2783"),
            SecretTextGenerator.GenerateConfigValue(_names, _values));
}
