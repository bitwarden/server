using Bit.RustSDK;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Crypto;

public sealed class RustSdkCipherTests
{
    [Fact]
    public void EncryptString_DecryptString_Roundtrip()
    {
        var orgKeys = RustSdkService.GenerateOrganizationKeys();
        var encrypted = RustSdkService.EncryptString("SuperSecretP@ssw0rd!", orgKeys.Key);

        Assert.StartsWith("2.", encrypted);
        Assert.Equal("SuperSecretP@ssw0rd!", RustSdkService.DecryptString(encrypted, orgKeys.Key));
    }

    [Fact]
    public void DecryptString_WithWrongKey_Throws()
    {
        var encryptionKey = RustSdkService.GenerateOrganizationKeys();
        var differentKey = RustSdkService.GenerateOrganizationKeys();

        var encrypted = RustSdkService.EncryptString("secret value", encryptionKey.Key);

        Assert.Throws<RustSdkException>(() =>
            RustSdkService.DecryptString(encrypted, differentKey.Key));
    }
}
