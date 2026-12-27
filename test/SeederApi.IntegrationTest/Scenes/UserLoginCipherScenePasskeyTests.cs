using Bit.Core.Entities;
using Bit.Core.Repositories;
using Bit.Core.Vault.Entities;
using Bit.Core.Vault.Repositories;
using Bit.Seeder.Factories;
using Bit.Seeder.Scenes;
using Bit.Seeder.Services;
using Bit.SeederApi.IntegrationTest.Crypto;
using NSubstitute;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Scenes;

public class UserLoginCipherScenePasskeyTests
{
    private readonly User _user;
    private readonly string _userKey;
    private readonly IUserRepository _userRepository = Substitute.For<IUserRepository>();
    private readonly ICipherRepository _cipherRepository = Substitute.For<ICipherRepository>();
    private readonly IFolderRepository _folderRepository = Substitute.For<IFolderRepository>();
    private readonly IManglerService _manglerService = Substitute.For<IManglerService>();

    public UserLoginCipherScenePasskeyTests()
    {
        (_user, _userKey) = TestKeys.NewUser();
        _userRepository.GetByIdAsync(_user.Id).Returns(_user);
        _folderRepository.GetManyByUserIdAsync(_user.Id).Returns([]);
        _manglerService.GetMangleMap().Returns([]);
    }

    [Fact]
    public async Task SeedAsync_PasskeyWithKnownKeyMaterial_PersistsEachFieldUnswapped()
    {
        Cipher? saved = null;
        await _cipherRepository.CreateAsync(Arg.Do<Cipher>(c => saved = c));

        await new UserLoginCipherScene(_userRepository, _cipherRepository, _folderRepository, _manglerService)
            .SeedAsync(new UserLoginCipherScene.Request
            {
                UserId = _user.Id,
                UserKeyB64 = _userKey,
                Name = "Login",
                Passkeys =
                [
                    new()
                    {
                        RpId = "rp.example",
                        RpName = "RP Name",
                        UserName = "user-name",
                        CredentialId = "5096ee6c-448c-47a6-bfad-28dd9e14d4c6",
                        KeyValue = "key-value",
                        UserHandle = "user-handle",
                        UserDisplayName = "display-name"
                    }
                ]
            });

        using var vaultCryptoClient = await VaultCryptoClientFactory.CreateForUserAsync(_user, _userKey);
        var passkey = Assert.Single(vaultCryptoClient.Decrypt(saved!)["login"]!["fido2Credentials"]!.AsArray())!;
        Assert.Equal("rp.example", (string?)passkey["rpId"]);
        Assert.Equal("RP Name", (string?)passkey["rpName"]);
        Assert.Equal("user-name", (string?)passkey["userName"]);
        Assert.Equal("5096ee6c-448c-47a6-bfad-28dd9e14d4c6", (string?)passkey["credentialId"]);
        Assert.Equal("key-value", (string?)passkey["keyValue"]);
        Assert.Equal("user-handle", (string?)passkey["userHandle"]);
        Assert.Equal("display-name", (string?)passkey["userDisplayName"]);
    }
}
