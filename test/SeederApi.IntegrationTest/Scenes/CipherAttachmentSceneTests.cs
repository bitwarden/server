using System.Text.Json;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Core.Vault.Entities;
using Bit.Core.Vault.Enums;
using Bit.Core.Vault.Models.Data;
using Bit.Core.Vault.Repositories;
using Bit.Seeder.Enums;
using Bit.Seeder.Factories;
using Bit.Seeder.Models;
using Bit.Seeder.Scenes;
using Bit.Seeder.Sdk;
using Bit.Seeder.Services;
using Bit.SeederApi.IntegrationTest.Crypto;
using NSubstitute;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Scenes;

public class CipherAttachmentSceneTests
{
    private const string _sampleTxt = "mock-seeder-data-recovery-codes-1.txt";
    private const string _samplePdf = "mock-seeder-data-expense-report-3.pdf";

    private readonly User _user;
    private readonly string _userKey;
    private readonly Organization _organization;
    private readonly string _orgKey;
    private readonly IUserRepository _userRepository = Substitute.For<IUserRepository>();
    private readonly IOrganizationRepository _organizationRepository = Substitute.For<IOrganizationRepository>();
    private readonly ICipherRepository _cipherRepository = Substitute.For<ICipherRepository>();
    private readonly IAttachmentStorageService _storage = Substitute.For<IAttachmentStorageService>();
    private readonly IManglerService _manglerService = Substitute.For<IManglerService>();
    private readonly List<CipherAttachment> _savedAttachments = [];
    private readonly Dictionary<Guid, Cipher> _stored = [];

    public CipherAttachmentSceneTests()
    {
        (_user, _userKey) = TestKeys.NewUser();
        (_organization, _orgKey) = TestKeys.NewOrganization();
        _userRepository.GetByIdAsync(_user.Id).Returns(_user);
        _organizationRepository.GetByIdAsync(_organization.Id).Returns(_organization);
        _manglerService.GetMangleMap().Returns([]);
        _cipherRepository.UpdateAttachmentAsync(Arg.Do<CipherAttachment>(a =>
        {
            _savedAttachments.Add(a);
            _stored[a.Id].AddAttachment(
                a.AttachmentId, JsonSerializer.Deserialize<CipherAttachment.MetaData>(a.AttachmentData)!);
        }));
    }

    [Fact]
    public async Task SeedAsync_PersonalCipher_RecordsV1AttachmentAndKeepsItOnReplaceAsync()
    {
        var cipher = StubCipher(await CreatePersonalCipherAsync(CipherEncryptionType.UserKey));
        var seededRevision = cipher.RevisionDate = DateTime.UtcNow.AddDays(-1);

        await Scene().SeedAsync(new CipherAttachmentScene.Request
        {
            CipherId = cipher.Id,
            UserKey = _userKey,
            Attachments = [new() { File = _sampleTxt, FileName = "recovery-codes.txt" }]
        });

        var saved = Assert.Single(_savedAttachments);
        var meta = JsonSerializer.Deserialize<CipherAttachment.MetaData>(saved.AttachmentData)!;
        Assert.Equal(["recovery-codes.txt"], await DecryptFileNamesAsync(cipher.Id));
        Assert.StartsWith("2.", meta.Key);
        await _storage.Received(1).UploadNewAttachmentAsync(
            Arg.Any<Stream>(), Arg.Any<Cipher>(), Arg.Is<CipherAttachment.MetaData>(m => m.AttachmentId == saved.AttachmentId));
        await _cipherRepository.Received(1).ReplaceAsync(Arg.Is<Cipher>(c =>
            c.RevisionDate > seededRevision && c.GetAttachments()!.ContainsKey(saved.AttachmentId)));
    }

    [Fact]
    public async Task SeedAsync_CipherKeyCipher_WrapsAttachmentWithCipherKeyAsync()
    {
        var cipher = StubCipher(await CreatePersonalCipherAsync(CipherEncryptionType.CipherKey));

        await Scene().SeedAsync(new CipherAttachmentScene.Request
        {
            CipherId = cipher.Id,
            UserKey = _userKey,
            Attachments = [new() { File = _sampleTxt }]
        });

        var meta = JsonSerializer.Deserialize<CipherAttachment.MetaData>(Assert.Single(_savedAttachments).AttachmentData)!;
        Assert.StartsWith("2.", meta.Key);
        Assert.Equal([_sampleTxt], await DecryptFileNamesAsync(cipher.Id));
        // A folder name is encrypted with the user key, so this decrypts the file name with the user key.
        using var vaultCryptoClient = await VaultCryptoClientFactory.CreateForUserAsync(_user, _userKey);
        Assert.Throws<VaultCryptoException.DecryptionFailed>(() =>
            vaultCryptoClient.DecryptFolder(ServerResponses.ForFolder(new Folder { Name = meta.FileName })));
    }

    [Fact]
    public async Task SeedAsync_V0Requested_RecordsAttachmentWithoutKeyAsync()
    {
        var cipher = StubCipher(await CreatePersonalCipherAsync(CipherEncryptionType.UserKey));

        await Scene().SeedAsync(new CipherAttachmentScene.Request
        {
            CipherId = cipher.Id,
            UserKey = _userKey,
            Attachments = [new() { File = _sampleTxt, AttachmentVersion = "v0" }]
        });

        var meta = JsonSerializer.Deserialize<CipherAttachment.MetaData>(Assert.Single(_savedAttachments).AttachmentData)!;
        Assert.Null(meta.Key);
        Assert.Equal([_sampleTxt], await DecryptFileNamesAsync(cipher.Id));
    }

    [Fact]
    public async Task SeedAsync_OrganizationCipherWithTwoFiles_ReplaceKeepsBothAsync()
    {
        var cipher = StubCipher(await CreateOrganizationCipherAsync());

        await Scene().SeedAsync(new CipherAttachmentScene.Request
        {
            CipherId = cipher.Id,
            OrganizationKey = _orgKey,
            Attachments = [new() { File = _sampleTxt }, new() { File = _samplePdf }]
        });

        Assert.Equal([_sampleTxt, _samplePdf], await DecryptFileNamesAsync(cipher.Id));
        await _cipherRepository.Received(1).ReplaceAsync(Arg.Is<Cipher>(c => c.GetAttachments()!.Count == 2));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SeedAsync_WrongUserKey_ThrowsWithoutSavingAsync(bool useCipherKey)
    {
        var encryption = useCipherKey ? CipherEncryptionType.CipherKey : CipherEncryptionType.UserKey;
        var cipher = StubCipher(await CreatePersonalCipherAsync(encryption));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Scene().SeedAsync(new CipherAttachmentScene.Request
        {
            CipherId = cipher.Id,
            UserKey = TestKeys.NewUser().UserKey,
            Attachments = [new() { File = _sampleTxt }]
        }));

        Assert.Contains("Pass the key of the cipher's owner", exception.Message);
        Assert.Empty(_savedAttachments);
    }

    [Fact]
    public async Task SeedAsync_AzureStoreUploadFails_SavesUnvalidatedV2MetadataFirstThenRemovesItAsync()
    {
        var cipher = StubCipher(await CreatePersonalCipherAsync(CipherEncryptionType.UserKey));
        _storage.FileUploadType.Returns(FileUploadType.Azure);
        _storage.GetAttachmentUploadUrlAsync(Arg.Any<Cipher>(), Arg.Do<CipherAttachment.MetaData>(m => m.ContainerName = "attachments-v2"))
            .Returns("http://127.0.0.1:1/attachments-v2/blob?sig=unreachable");

        await Assert.ThrowsAnyAsync<Exception>(() => Scene().SeedAsync(new CipherAttachmentScene.Request
        {
            CipherId = cipher.Id,
            UserKey = _userKey,
            Attachments = [new() { File = _sampleTxt }]
        }));

        var saved = Assert.Single(_savedAttachments);
        var meta = JsonSerializer.Deserialize<CipherAttachment.MetaData>(saved.AttachmentData)!;
        Assert.False(meta.Validated);
        Assert.Equal("attachments-v2", meta.ContainerName);
        await _storage.DidNotReceiveWithAnyArgs().UploadNewAttachmentAsync(default!, default!, default!);
        await _cipherRepository.Received(1).DeleteAttachmentAsync(cipher.Id, saved.AttachmentId);
        await _storage.Received(1).DeleteAttachmentAsync(cipher.Id, Arg.Is<CipherAttachment.MetaData>(m => m.AttachmentId == saved.AttachmentId));
    }

    private CipherAttachmentScene Scene() => new(
        _cipherRepository, _userRepository, _organizationRepository, _storage, _manglerService);

    /// <summary>
    /// Returns the file names in the order in which the scene saved the attachments.
    /// </summary>
    private async Task<IEnumerable<string?>> DecryptFileNamesAsync(Guid cipherId)
    {
        var cipher = _stored[cipherId];
        using var vaultCryptoClient = cipher.OrganizationId is null
            ? await VaultCryptoClientFactory.CreateForUserAsync(_user, _userKey)
            : await VaultCryptoClientFactory.CreateForOrganizationAsync(_organization, _orgKey);
        var fileNames = vaultCryptoClient.Decrypt(cipher)["attachments"]!.AsArray()
            .ToDictionary(attachment => (string)attachment!["id"]!, attachment => (string?)attachment!["fileName"]);
        return _savedAttachments.Select(attachment => fileNames[attachment.AttachmentId]);
    }

    private Cipher StubCipher(Cipher cipher)
    {
        _stored[cipher.Id] = cipher;
        _cipherRepository.GetByIdAsync(cipher.Id).Returns(_ => _stored[cipher.Id].Clone());
        return cipher;
    }

    private async Task<Cipher> CreatePersonalCipherAsync(CipherEncryptionType encryption)
    {
        using var vaultCryptoClient = await VaultCryptoClientFactory.CreateForUserAsync(_user, _userKey);
        return CreateCipher(vaultCryptoClient, encryption, userId: _user.Id);
    }

    private async Task<Cipher> CreateOrganizationCipherAsync()
    {
        using var vaultCryptoClient = await VaultCryptoClientFactory.CreateForOrganizationAsync(_organization, _orgKey);
        return CreateCipher(vaultCryptoClient, CipherEncryptionType.UserKey, organizationId: _organization.Id);
    }

    private static Cipher CreateCipher(
        VaultCryptoClient vaultCryptoClient, CipherEncryptionType encryption, Guid? userId = null, Guid? organizationId = null) =>
        LoginCipherSeeder.Create(vaultCryptoClient, new CipherSeed
        {
            Type = CipherType.Login,
            Name = "Host",
            CipherEncryption = encryption,
            UserId = userId,
            OrganizationId = organizationId,
            Login = new LoginViewDto { Username = "host@example.com" }
        });
}
