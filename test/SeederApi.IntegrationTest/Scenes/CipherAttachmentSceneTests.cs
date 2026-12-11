using System.Text.Json;
using Bit.Core.Enums;
using Bit.Core.Services;
using Bit.Core.Vault.Entities;
using Bit.Core.Vault.Enums;
using Bit.Core.Vault.Models.Data;
using Bit.Core.Vault.Repositories;
using Bit.RustSDK;
using Bit.Seeder.Enums;
using Bit.Seeder.Factories;
using Bit.Seeder.Models;
using Bit.Seeder.Scenes;
using Bit.Seeder.Services;
using NSubstitute;
using Xunit;

namespace Bit.SeederApi.IntegrationTest.Scenes;

public class CipherAttachmentSceneTests
{
    private const string _sampleTxt = "mock-seeder-data-recovery-codes-1.txt";
    private const string _samplePdf = "mock-seeder-data-expense-report-3.pdf";

    private static readonly string _userKey =
        RustSdkService.GenerateUserKeys("attach-scene@example.com", "asdfasdfasdf").Key;
    private static readonly string _orgKey = RustSdkService.GenerateOrganizationKeys().Key;

    private readonly ICipherRepository _cipherRepository = Substitute.For<ICipherRepository>();
    private readonly IAttachmentStorageService _storage = Substitute.For<IAttachmentStorageService>();
    private readonly IManglerService _manglerService = Substitute.For<IManglerService>();
    private readonly List<CipherAttachment> _savedAttachments = [];
    private readonly Dictionary<Guid, Cipher> _stored = [];

    public CipherAttachmentSceneTests()
    {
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
        var cipher = StubCipher(CreateCipher(_userKey, CipherEncryptionType.UserKey, userId: Guid.NewGuid()));
        var seededRevision = cipher.RevisionDate = DateTime.UtcNow.AddDays(-1);

        await Scene().SeedAsync(new CipherAttachmentScene.Request
        {
            CipherId = cipher.Id,
            UserKey = _userKey,
            Attachments = [new() { File = _sampleTxt, FileName = "recovery-codes.txt" }]
        });

        var saved = Assert.Single(_savedAttachments);
        var meta = JsonSerializer.Deserialize<CipherAttachment.MetaData>(saved.AttachmentData)!;
        Assert.Equal("recovery-codes.txt", RustSdkService.DecryptString(meta.FileName, _userKey));
        Assert.StartsWith("2.", meta.Key);
        await _storage.Received(1).UploadNewAttachmentAsync(
            Arg.Any<Stream>(), Arg.Any<Cipher>(), Arg.Is<CipherAttachment.MetaData>(m => m.AttachmentId == saved.AttachmentId));
        await _cipherRepository.Received(1).ReplaceAsync(Arg.Is<Cipher>(c =>
            c.RevisionDate > seededRevision && c.GetAttachments()!.ContainsKey(saved.AttachmentId)));
    }

    [Fact]
    public async Task SeedAsync_CipherKeyCipher_WrapsAttachmentWithCipherKeyAsync()
    {
        var cipher = StubCipher(CreateCipher(_userKey, CipherEncryptionType.CipherKey, userId: Guid.NewGuid()));

        await Scene().SeedAsync(new CipherAttachmentScene.Request
        {
            CipherId = cipher.Id,
            UserKey = _userKey,
            Attachments = [new() { File = _sampleTxt }]
        });

        var meta = JsonSerializer.Deserialize<CipherAttachment.MetaData>(Assert.Single(_savedAttachments).AttachmentData)!;
        Assert.StartsWith("2.", meta.Key);
        Assert.Throws<RustSdkException>(() => RustSdkService.DecryptString(meta.FileName, _userKey));
    }

    [Fact]
    public async Task SeedAsync_V0Requested_RecordsAttachmentWithoutKeyAsync()
    {
        var cipher = StubCipher(CreateCipher(_userKey, CipherEncryptionType.UserKey, userId: Guid.NewGuid()));

        await Scene().SeedAsync(new CipherAttachmentScene.Request
        {
            CipherId = cipher.Id,
            UserKey = _userKey,
            Attachments = [new() { File = _sampleTxt, AttachmentVersion = "v0" }]
        });

        var meta = JsonSerializer.Deserialize<CipherAttachment.MetaData>(Assert.Single(_savedAttachments).AttachmentData)!;
        Assert.Null(meta.Key);
        Assert.Equal(_sampleTxt, RustSdkService.DecryptString(meta.FileName, _userKey));
    }

    [Fact]
    public async Task SeedAsync_OrganizationCipherWithTwoFiles_ReplaceKeepsBothAsync()
    {
        var cipher = StubCipher(CreateCipher(_orgKey, CipherEncryptionType.UserKey, organizationId: Guid.NewGuid()));

        await Scene().SeedAsync(new CipherAttachmentScene.Request
        {
            CipherId = cipher.Id,
            OrganizationKey = _orgKey,
            Attachments = [new() { File = _sampleTxt }, new() { File = _samplePdf }]
        });

        var names = _savedAttachments
            .Select(a => JsonSerializer.Deserialize<CipherAttachment.MetaData>(a.AttachmentData)!)
            .Select(m => RustSdkService.DecryptString(m.FileName, _orgKey));
        Assert.Equal([_sampleTxt, _samplePdf], names);
        await _cipherRepository.Received(1).ReplaceAsync(Arg.Is<Cipher>(c => c.GetAttachments()!.Count == 2));
    }

    [Fact]
    public async Task SeedAsync_AzureStoreUploadFails_SavesUnvalidatedV2MetadataFirstThenRemovesItAsync()
    {
        var cipher = StubCipher(CreateCipher(_userKey, CipherEncryptionType.UserKey, userId: Guid.NewGuid()));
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

    private CipherAttachmentScene Scene() => new(_cipherRepository, _storage, _manglerService);

    private Cipher StubCipher(Cipher cipher)
    {
        _stored[cipher.Id] = cipher;
        _cipherRepository.GetByIdAsync(cipher.Id).Returns(_ => _stored[cipher.Id].Clone());
        return cipher;
    }

    private static Cipher CreateCipher(
        string key, CipherEncryptionType encryption, Guid? userId = null, Guid? organizationId = null) =>
        LoginCipherSeeder.Create(new CipherSeed
        {
            Type = CipherType.Login,
            Name = "Host",
            EncryptionKey = key,
            CipherEncryption = encryption,
            UserId = userId,
            OrganizationId = organizationId,
            Login = new LoginViewDto { Username = "host@example.com" }
        });
}
