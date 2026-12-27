using Bit.Core.Vault.Enums;
using Bit.Seeder.Options;
using Bit.Seeder.Pipeline;
using Bit.Seeder.Steps;
using Bit.SeederApi.IntegrationTest.Crypto;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Steps;

public class GeneratePersonalCiphersStepTests
{
    [Fact]
    public void Execute_DensityCipherTypesAndNoTypeDist_CreatesOnlyDensityCipherTypes()
    {
        var context = SeederStepTestHelpers.NewContext(new SeederSettings());
        InitGeneratorStep.FromDomain(SeederStepTestHelpers.TestDomain).Execute(context);
        context.Registry.UserDigests.Add(TestKeys.NewUserDigest());
        var density = new DensityProfile { CipherTypeDistribution = new((CipherType.SecureNote, 1.0)) };

        new GeneratePersonalCiphersStep(5, density: density).Execute(context);

        Assert.NotEmpty(context.Ciphers);
        Assert.All(context.Ciphers, cipher => Assert.Equal(CipherType.SecureNote, cipher.Type));
    }
}
