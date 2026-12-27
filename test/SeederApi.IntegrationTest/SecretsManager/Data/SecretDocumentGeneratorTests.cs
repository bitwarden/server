using System.Security.Cryptography;
using System.Text.Json;
using Bit.Seeder.SecretsManager.Data;
using Bogus;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.SecretsManager.Data;

public class SecretDocumentGeneratorTests
{
    private const int _samples = 200;

    [Fact]
    public void GenerateJsonDocument_FixedSeeds_ReturnsExactSecret()
    {
        var (key, value) = SecretDocumentGenerator.GenerateJsonDocument(new Randomizer(1), new Randomizer(2));

        Assert.Equal("OAUTH_CLIENTS_JSON", key);
        Assert.Equal(15_719, value.Length);
        Assert.StartsWith(
            """
            {
              "version": 1,
              "credentials": [
                {
                  "clientId": "2495c693-e3b9-7c6f-3898-b7dd200bc116",
                  "clientSecret": "fake_8q32cbqwtnx3oxz31cuoqo3199hyk0hcEXAMPLE",
            """,
            value);
    }

    [Fact]
    public void GenerateKeyMaterial_FixedSeeds_ReturnsExactSecret()
    {
        var (key, value) = SecretDocumentGenerator.GenerateKeyMaterial(new Randomizer(1), new Randomizer(2));

        Assert.Equal("SAML_SIGNING_PRIVATE_KEY", key);
        Assert.Equal(3_321, value.Length);
        Assert.StartsWith(
            "-----BEGIN FAKE RSA PRIVATE KEY-----\nk8aVJLnjb3w4mLfdIAvBFh7sLvC9FkbyqeaTbGJpM++FWrkKU7D1qEeBL/9yvGUr\n",
            value);
    }

    [Fact]
    public void GenerateConfigFile_FixedSeeds_ReturnsExactSecret()
    {
        var (key, value) = SecretDocumentGenerator.GenerateConfigFile(new Randomizer(1), new Randomizer(2));

        Assert.Equal("WORKER_CONFIG_FILE", key);
        Assert.Equal(6_310, value.Length);
        Assert.StartsWith(
            "[upstream.1]\nhost = node-62f14c.example\nport = 29767\nusername = svc_80r10i\npassword = dap8q32cbqwtnx3oxz31cuoq\n",
            value);
    }

    [Fact]
    public void GenerateJsonDocument_ManySeeds_ParsesAndStaysInSizeRange() =>
        Assert.All(Enumerable.Range(0, _samples), seed =>
        {
            var (_, value) = SecretDocumentGenerator.GenerateJsonDocument(new Randomizer(seed), new Randomizer(seed));

            using var document = JsonDocument.Parse(value);
            Assert.NotEqual(0, document.RootElement.GetProperty("credentials").GetArrayLength());
            Assert.InRange(value.Length, 1_000, 20_250);
        });

    [Fact]
    public void GenerateKeyMaterial_ManySeeds_IsSizedLikeAnRsaKeyButImportsAsNone() =>
        Assert.All(Enumerable.Range(0, _samples), seed =>
        {
            var (_, value) = SecretDocumentGenerator.GenerateKeyMaterial(new Randomizer(seed), new Randomizer(seed));

            using var rsa = RSA.Create();
            Assert.Throws<ArgumentException>(() => rsa.ImportFromPem(value));
            Assert.Contains(value.Length, new[] { 1_696, 3_321 });
        });

    [Fact]
    public void GenerateConfigFile_ManySeeds_StaysInSizeRange() =>
        Assert.All(Enumerable.Range(0, _samples), seed =>
        {
            var (_, value) = SecretDocumentGenerator.GenerateConfigFile(new Randomizer(seed), new Randomizer(seed));

            Assert.InRange(value.Length, 498, 8_120);
        });
}
