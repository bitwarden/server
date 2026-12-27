using Bit.Core.Vault.Entities;
using Bit.Core.Vault.Enums;
using Bit.Seeder.Data.Distributions;
using Bit.Seeder.Data.Enums;
using Bit.Seeder.Data.Generators;
using Bit.Seeder.Data.Static;
using Bit.Seeder.Factories;
using Bit.Seeder.Pipeline;
using Bit.Seeder.Sdk;
using Bit.Seeder.Steps;
using Bit.SeederApi.IntegrationTest.Crypto;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Steps;

/// <summary>
/// Verifies that the cipher generation steps spread login passwords over every strength of the default
/// password distribution when logins lead the cipher type mix, as they do in the default mix. The generator
/// comes from <see cref="InitGeneratorStep"/>, which builds it without a cipher count, as the preset path does.
/// Each login's password must be the pooled or the unique password of the strength its position selects.
/// </summary>
public sealed class GeneratedLoginPasswordStrengthTests
{
    // 300 ciphers give 180 logins, of which 9 have the rarest strength (VeryStrong)
    private const int _cipherCount = 300;

    // The default mix's 60% login share and position, without SSH keys: composing the first SSH key cipher
    // builds a pool of 500 RSA keys, which takes about 30 seconds.
    private static readonly Distribution<CipherType> _loginsLeadTheMix = new(
        (CipherType.Login, 0.60),
        (CipherType.SecureNote, 0.40));

    [Fact]
    public async Task GenerateCiphersStep_LoginsLeadTheTypeMix_LoginsCoverAllFiveStrengths()
    {
        var context = SeederStepTestHelpers.NewContext(new SeederSettings());
        SeederStepTestHelpers.PreloadOrganization(context);
        InitGeneratorStep.FromDomain(SeederStepTestHelpers.TestDomain).Execute(context);

        await new GenerateCiphersStep(_cipherCount, _loginsLeadTheMix).ExecuteAsync(context);

        using var vaultCryptoClient = await VaultCryptoClientFactory.CreateForOrganizationAsync(
            context.RequireOrganization(), context.RequireOrgKey());
        AssertLoginsCoverAllFiveStrengths(context, context.Ciphers, vaultCryptoClient);
    }

    [Fact]
    public async Task GeneratePersonalCiphersStep_LoginsLeadTheTypeMix_LoginsCoverAllFiveStrengths()
    {
        var context = SeederStepTestHelpers.NewContext(new SeederSettings());
        InitGeneratorStep.FromDomain(SeederStepTestHelpers.TestDomain).Execute(context);
        var user = TestKeys.NewUserDigest();
        context.Registry.UserDigests.Add(user);

        new GeneratePersonalCiphersStep(_cipherCount, _loginsLeadTheMix).Execute(context);

        using var vaultCryptoClient = await VaultCryptoClientFactory.CreateForUserAsync(user);
        AssertLoginsCoverAllFiveStrengths(context, context.Ciphers, vaultCryptoClient);
    }

    private static void AssertLoginsCoverAllFiveStrengths(
        SeederContext context,
        IReadOnlyList<Cipher> ciphers,
        VaultCryptoClient vaultCryptoClient)
    {
        // Logins lead the mix, so a login's position in the cipher list is its login index
        var loginCount = CipherComposer.CountLogins(_loginsLeadTheMix, _cipherCount);
        var generator = context.RequireGenerator();
        var strengthsSeen = new HashSet<PasswordStrength>();

        foreach (var (cipher, index) in ciphers.Select((cipher, index) => (cipher, index)))
        {
            if (cipher.Type != CipherType.Login)
            {
                continue;
            }

            var strength = PasswordDistributions.Realistic.Select(index, loginCount);
            var password = (string?)vaultCryptoClient.Decrypt(cipher)["login"]!["password"];

            var isPooled = password == Passwords.GetPassword(index, strength);
            var isUnique = UniquePasswordGenerator.Supports(strength)
                && password == generator.UniquePassword.GenerateByIndex(index, strength);
            Assert.True(isPooled || isUnique, $"The login at index {index} has neither the pooled nor the unique password of strength {strength}");

            strengthsSeen.Add(strength);
        }

        Assert.Equal(Enum.GetValues<PasswordStrength>().Order(), strengthsSeen.Order());
    }
}
