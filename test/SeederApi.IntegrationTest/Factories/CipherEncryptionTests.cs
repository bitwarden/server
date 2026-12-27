using Bit.Core.Vault.Enums;
using Bit.Seeder.Factories;
using Bit.Seeder.Models;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Factories;

public class CipherEncryptionTests
{
    [Fact]
    public void CreateEntity_BlobEncryptedCipher_StoresTheDataUnchanged()
    {
        const string blob = """{"format_version":1,"content":"blob"}""";
        var encrypted = new EncryptedCipherDto { Data = blob, Key = "wrapped cipher key" };

        var cipher = CipherEncryption.CreateEntity(
            encrypted, encrypted.ToLoginData(), CipherType.Login, organizationId: null, userId: Guid.NewGuid());

        Assert.Equal(blob, cipher.Data);
        Assert.True(cipher.IsDataBlobEncrypted());
        Assert.Equal("wrapped cipher key", cipher.Key);
    }
}
