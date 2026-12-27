using System.Text.Json;
using System.Text.Json.Nodes;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.Entities;
using Bit.Core.Vault.Enums;
using Bit.RustSDK;
using Bit.Seeder.Extensions;
using Bit.Seeder.Factories;
using Bit.Seeder.Models;
using Bit.Seeder.Sdk;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Crypto;

/// <summary>
/// Checks that keys and ciphers made by <c>util/RustSdk</c> and by <c>bitwarden-seeder-server</c> work in the other library, while
/// the Seeder uses both.
/// </summary>
public class CrossLibraryKeyTests
{
    private const string _email = "owner@example.com";
    private const string _plaintext = "Work";

    [Fact]
    public async Task RustSdkAccount_LoadsInSeederSdk_AndDecryptsRustSdkData()
    {
        var keys = RustSdkService.GenerateUserKeys(_email, UserSeeder.DefaultPassword);
        using var client = new SeederClient();

        await client.LoadUserKeysAsync(new User { Id = Guid.NewGuid(), PrivateKey = keys.PrivateKey }, keys.Key);

        using var vaultCryptoClient = client.VaultCrypto();
        var folder = vaultCryptoClient.DecryptFolder(JsonSerializer.Serialize(new
        {
            id = Guid.NewGuid(),
            name = RustSdkService.EncryptString(_plaintext, keys.Key),
            revisionDate = DateTime.UtcNow
        }));
        Assert.Equal(_plaintext, folder.Name);
    }

    [Fact]
    public async Task SeederSdkAccount_DataDecryptsInRustSdk()
    {
        var (user, keys) = (new User { Id = Guid.NewGuid() }, MakeKeys());
        user.PrivateKey = ((WrappedAccountCryptographicState.V1)keys.AccountCryptographicState).PrivateKey;
        using var client = new SeederClient();
        await client.LoadUserKeysAsync(user, keys.UserKey);

        using var vaultCryptoClient = client.VaultCrypto();
        var folder = vaultCryptoClient.EncryptFolder(new FolderAddEditRequest(_plaintext));

        Assert.Equal(_plaintext, RustSdkService.DecryptString(folder.Name, keys.UserKey));
    }

    [Fact]
    public void SeederSdkAccount_UnlocksInRustSdkWithTheMasterPassword()
    {
        var keys = MakeKeys();

        var changed = RustSdkService.ChangeUserKdf(
            UserSeeder.DefaultPassword,
            _email,
            keys.MasterPasswordUnlock.MasterKeyWrappedUserKey,
            new KdfSettings(0, UserSeed.DefaultKdfIterations, null, null),
            new KdfSettings(0, UserSeed.DefaultKdfIterations, null, null));

        Assert.Equal(keys.MasterPasswordAuthentication.MasterPasswordAuthenticationHash, changed.MasterPasswordHash);
    }

    [Fact]
    public async Task RustSdkOrganization_LoadsInSeederSdk()
    {
        var keys = RustSdkService.GenerateOrganizationKeys();
        using var client = new SeederClient();
        var organization = new Organization { Id = Guid.NewGuid(), PrivateKey = keys.PrivateKey };

        await client.LoadOrganizationKeysAsync(organization, keys.Key);

        using var keySharing = client.KeySharing();
        var memberKey = keySharing.ShareOrganizationKeyWithMember(organization.Id.ToString(), MakeKeys().PublicKey);
        Assert.StartsWith("4.", memberKey);
    }

    [Fact]
    public async Task RustSdkCipherWithCipherKey_DecryptsInSeederSdk()
    {
        var (user, userKey) = TestKeys.NewUser();
        using var vaultCryptoClient = await VaultCryptoClientFactory.CreateForUserAsync(user, userKey);
        var encrypted = JsonNode.Parse(RustSdkService.EncryptFieldsWithCipherKey(
            """{ "type": 2, "name": "Work", "secureNote": { "type": 0 } }""", """["name"]""", userKey))!;
        encrypted["creationDate"] = DateTime.UtcNow;
        encrypted["revisionDate"] = DateTime.UtcNow;

        var cipher = JsonNode.Parse(vaultCryptoClient.DecryptCipher(encrypted.ToJsonString()))!;

        Assert.NotNull(encrypted["key"]);
        Assert.Equal(_plaintext, (string?)cipher["name"]);
    }

    [Fact]
    public async Task SeederSdkCipherWithoutCipherKey_DecryptsInRustSdk()
    {
        var (user, userKey) = TestKeys.NewUser();
        using var vaultCryptoClient = await VaultCryptoClientFactory.CreateForUserAsync(user, userKey);

        var cipher = SecureNoteCipherSeeder.Create(new CipherSeed
        {
            Type = CipherType.SecureNote,
            Name = _plaintext,
            VaultCryptoClient = vaultCryptoClient,
            UserId = user.Id
        });

        Assert.Equal(_plaintext, RustSdkService.DecryptString((string)JsonNode.Parse(cipher.Data)!["Name"]!, userKey));
    }

    private static V1MasterPasswordRegistrationResponse MakeKeys() =>
        UserSeeder.MakeKeys(_email, UserSeeder.DefaultPassword, UserSeed.DefaultKdfIterations);
}
