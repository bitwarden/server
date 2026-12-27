using System.Text.Json;
using Bit.Seeder.Sdk;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Crypto;

/// <summary>
/// Covers the generated C# bindings and the native library of <c>bitwarden-seeder-server</c>. The Rust tests of that
/// crate cover its operations.
/// </summary>
public class SeederSdkTests
{
    private const string FolderName = "Work";

    [Fact]
    public async Task RegisteredAccount_LoadedInNewClient_DecryptsItsFolder()
    {
        var registration = Register("owner@example.com");
        using var client = await CreateClientAsync(registration);
        using var laterClient = await CreateClientAsync(registration);

        var encrypted = EncryptFolder(client);
        var decrypted = DecryptFolder(laterClient, encrypted);

        Assert.StartsWith("2.", encrypted);
        Assert.Equal(FolderName, decrypted.Name);
    }

    [Fact]
    public async Task DecryptFolder_OfAnotherAccount_Throws()
    {
        using var client = await CreateClientAsync(Register("owner@example.com"));
        using var otherClient = await CreateClientAsync(Register("other@example.com"));

        var encrypted = EncryptFolder(otherClient);

        Assert.Throws<VaultCryptoException.DecryptionFailed>(() => DecryptFolder(client, encrypted));
    }

    [Fact]
    public async Task LoadUserKeys_UserKeyOfAnotherAccount_Throws()
    {
        var registration = Register("owner@example.com");
        var otherRegistration = Register("other@example.com");

        await Assert.ThrowsAsync<KeyLoadingException.UserPrivateKeyUnwrapFailed>(
            () => CreateClientAsync(registration with { UserKey = otherRegistration.UserKey }));
    }

    private static V1MasterPasswordRegistrationResponse Register(string email)
    {
        using var client = new SeederClient();
        using var keyCreation = client.KeyCreation();
        return keyCreation.MakeV1MasterPasswordRegistration(
            new MasterPasswordRegistrationRequest(email, "asdfasdfasdf"), new Kdf.Pbkdf2(5_000));
    }

    private static async Task<SeederClient> CreateClientAsync(V1MasterPasswordRegistrationResponse registration)
    {
        var client = new SeederClient();
        using var keyLoading = client.KeyLoading();
        await keyLoading.LoadUserKeys(
            Guid.NewGuid().ToString(), registration.UserKey, registration.AccountCryptographicState);
        return client;
    }

    private static string EncryptFolder(SeederClient client)
    {
        using var vaultCryptoClient = client.VaultCrypto();
        return vaultCryptoClient.EncryptFolder(new FolderAddEditRequest(FolderName)).Name;
    }

    private static FolderView DecryptFolder(SeederClient client, string encryptedName)
    {
        using var vaultCryptoClient = client.VaultCrypto();
        return vaultCryptoClient.DecryptFolder(JsonSerializer.Serialize(new
        {
            id = Guid.NewGuid(),
            name = encryptedName,
            revisionDate = DateTime.UtcNow
        }));
    }
}
