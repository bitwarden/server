using System.Text.Json;
using Bit.Core.Services;
using Bit.Core.Vault.Entities;
using Bit.Core.Vault.Enums;
using Bit.Core.Vault.Models.Data;
using Bit.Core.Vault.Repositories;
using Bit.Core.Vault.Services;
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
    private static readonly string _otherUserKey =
        RustSdkService.GenerateUserKeys("someone-else@example.com", "asdfasdfasdf").Key;

    private readonly ICipherRepository _cipherRepository = Substitute.For<ICipherRepository>();
    private readonly IAttachmentStorageService _storage = Substitute.For<IAttachmentStorageService>();
    private readonly IManglerService _manglerService = Substitute.For<IManglerService>();
    private readonly List<CipherAttachment> _savedAttachments = [];
    private readonly List<(Guid CipherId, string AttachmentId, byte[] Blob)> _uploads = [];
    private readonly Dictionary<Guid, Cipher> _stored = [];

    public CipherAttachmentSceneTests()
    {
        _manglerService.GetMangleMap().Returns([]);
        // Mimic Cipher_UpdateAttachment: the stored row gains the attachment, the scene's own copy does not.
        _cipherRepository.UpdateAttachmentAsync(Arg.Do<CipherAttachment>(a =>
        {
            _savedAttachments.Add(a);
            _stored[a.Id].AddAttachment(
                a.AttachmentId, JsonSerializer.Deserialize<CipherAttachment.MetaData>(a.AttachmentData)!);
        }));
        _storage.UploadNewAttachmentAsync(
                Arg.Any<Stream>(), Arg.Any<Cipher>(), Arg.Any<CipherAttachment.MetaData>())
            .Returns(call =>
            {
                using var copy = new MemoryStream();
                call.Arg<Stream>().CopyTo(copy);
                _uploads.Add((call.Arg<Cipher>().Id, call.Arg<CipherAttachment.MetaData>().AttachmentId, copy.ToArray()));
                return Task.CompletedTask;
            });
    }

    [Fact]
    public async Task SeedAsync_PersonalCipher_UploadsBlobAndRecordsV1MetadataAsync()
    {
        var cipher = StubCipher(CreateCipher(_userKey, CipherEncryptionType.UserKey, userId: Guid.NewGuid()));
        var seededRevision = cipher.RevisionDate = DateTime.UtcNow.AddDays(-1);

        var result = await Scene().SeedAsync(new CipherAttachmentScene.Request
        {
            CipherId = cipher.Id,
            UserKeyB64 = _userKey,
            Attachments = [new() { File = _sampleTxt, FileName = "recovery-codes.txt" }]
        });

        var saved = Assert.Single(_savedAttachments);
        Assert.Equal(cipher.Id, saved.Id);
        Assert.Equal(cipher.UserId, saved.UserId);
        Assert.Null(saved.OrganizationId);

        var meta = JsonSerializer.Deserialize<CipherAttachment.MetaData>(saved.AttachmentData)!;
        // v1: the name sits under the vault key, and the cipher has a wrapped attachment key.
        Assert.Equal("recovery-codes.txt", RustSdkService.DecryptString(meta.FileName, _userKey));
        Assert.StartsWith("2.", meta.Key);

        var upload = Assert.Single(_uploads);
        Assert.Equal(cipher.Id, upload.CipherId);
        Assert.Equal(saved.AttachmentId, upload.AttachmentId);
        Assert.Equal(meta.Size, upload.Blob.Length);

        // Like CipherService, the cipher's own revision date moves. The row is re-read before the replace,
        // so the replace keeps the attachment the stored procedure added.
        await _cipherRepository.Received(2).GetByIdAsync(cipher.Id);
        await _cipherRepository.Received(1).ReplaceAsync(Arg.Is<Cipher>(c =>
            c.Id == cipher.Id &&
            c.RevisionDate > seededRevision &&
            c.GetAttachments()!.ContainsKey(saved.AttachmentId)));

        var attachment = Assert.Single(result.Result.Attachments);
        Assert.Equal(cipher.Id, result.Result.CipherId);
        Assert.Equal(saved.AttachmentId, attachment.AttachmentId);
        Assert.Equal("recovery-codes.txt", attachment.FileName);
        Assert.Equal(meta.Size, attachment.Size);
    }

    [Fact]
    public async Task SeedAsync_CipherKeyCipher_WrapsAttachmentWithCipherKeyAsync()
    {
        var cipher = StubCipher(CreateCipher(_userKey, CipherEncryptionType.CipherKey, userId: Guid.NewGuid()));
        Assert.False(string.IsNullOrEmpty(cipher.Key));

        await Scene().SeedAsync(new CipherAttachmentScene.Request
        {
            CipherId = cipher.Id,
            UserKeyB64 = _userKey,
            Attachments = [new() { File = _sampleTxt }]
        });

        var meta = JsonSerializer.Deserialize<CipherAttachment.MetaData>(Assert.Single(_savedAttachments).AttachmentData)!;
        // v2: the name sits under the cipher key, so the vault key alone cannot open it.
        Assert.StartsWith("2.", meta.Key);
        Assert.Throws<RustSdkException>(() => RustSdkService.DecryptString(meta.FileName, _userKey));
    }

    [Fact]
    public async Task SeedAsync_OrganizationCipher_UsesOrganizationKeyAsync()
    {
        var organizationId = Guid.NewGuid();
        var cipher = StubCipher(CreateCipher(_orgKey, CipherEncryptionType.UserKey, organizationId: organizationId));

        await Scene().SeedAsync(new CipherAttachmentScene.Request
        {
            CipherId = cipher.Id,
            OrganizationKeyB64 = _orgKey,
            Attachments = [new() { File = _sampleTxt }, new() { File = _samplePdf }]
        });

        Assert.Equal(2, _savedAttachments.Count);
        Assert.Equal(2, _uploads.Count);
        Assert.All(_savedAttachments, a =>
        {
            Assert.Equal(organizationId, a.OrganizationId);
            Assert.Null(a.UserId);
        });

        var names = _savedAttachments
            .Select(a => JsonSerializer.Deserialize<CipherAttachment.MetaData>(a.AttachmentData)!)
            .Select(m => RustSdkService.DecryptString(m.FileName, _orgKey));
        // Without a FileName the vault shows the sample's own name.
        Assert.Equal([_sampleTxt, _samplePdf], names);
        Assert.Equal(2, _savedAttachments.Select(a => a.AttachmentId).Distinct().Count());
        // One replace after the loop, carrying both attachments.
        await _cipherRepository.Received(1).ReplaceAsync(Arg.Is<Cipher>(c => c.GetAttachments()!.Count == 2));
    }

    [Fact]
    public async Task SeedAsync_OrganizationCipherWithUserKeyOnly_ThrowsAsync()
    {
        var cipher = StubCipher(CreateCipher(_orgKey, CipherEncryptionType.UserKey, organizationId: Guid.NewGuid()));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Scene().SeedAsync(
            new CipherAttachmentScene.Request
            {
                CipherId = cipher.Id,
                UserKeyB64 = _userKey,
                Attachments = [new() { File = _sampleTxt }]
            }));

        Assert.Contains("OrganizationKeyB64", ex.Message);
        await AssertNothingWrittenAsync();
    }

    [Fact]
    public async Task SeedAsync_PersonalCipherWithOrganizationKeyOnly_ThrowsAsync()
    {
        var cipher = StubCipher(CreateCipher(_userKey, CipherEncryptionType.UserKey, userId: Guid.NewGuid()));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Scene().SeedAsync(
            new CipherAttachmentScene.Request
            {
                CipherId = cipher.Id,
                OrganizationKeyB64 = _orgKey,
                Attachments = [new() { File = _sampleTxt }]
            }));

        Assert.Contains("UserKeyB64", ex.Message);
        await AssertNothingWrittenAsync();
    }

    [Fact]
    public async Task SeedAsync_UnknownCipher_ThrowsAsync()
    {
        var cipherId = Guid.NewGuid();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Scene().SeedAsync(
            new CipherAttachmentScene.Request
            {
                CipherId = cipherId,
                UserKeyB64 = _userKey,
                Attachments = [new() { File = _sampleTxt }]
            }));

        Assert.Contains(cipherId.ToString(), ex.Message);
        await AssertNothingWrittenAsync();
    }

    [Fact]
    public async Task SeedAsync_NoAttachments_ThrowsAsync()
    {
        var cipher = StubCipher(CreateCipher(_userKey, CipherEncryptionType.UserKey, userId: Guid.NewGuid()));

        await Assert.ThrowsAsync<InvalidOperationException>(() => Scene().SeedAsync(
            new CipherAttachmentScene.Request { CipherId = cipher.Id, UserKeyB64 = _userKey, Attachments = [] }));

        await AssertNothingWrittenAsync();
    }

    [Fact]
    public async Task SeedAsync_UnknownSampleFile_ThrowsBeforeWritingAsync()
    {
        var cipher = StubCipher(CreateCipher(_userKey, CipherEncryptionType.UserKey, userId: Guid.NewGuid()));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Scene().SeedAsync(
            new CipherAttachmentScene.Request
            {
                CipherId = cipher.Id,
                UserKeyB64 = _userKey,
                Attachments = [new() { File = "does-not-exist.txt" }]
            }));

        Assert.Contains("does-not-exist.txt", ex.Message);
        await AssertNothingWrittenAsync();
    }

    [Fact]
    public async Task SeedAsync_NoopAttachmentStorage_ThrowsAsync()
    {
        var cipher = StubCipher(CreateCipher(_userKey, CipherEncryptionType.UserKey, userId: Guid.NewGuid()));
        var scene = new CipherAttachmentScene(_cipherRepository, new NoopAttachmentStorageService(), _manglerService);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => scene.SeedAsync(
            new CipherAttachmentScene.Request
            {
                CipherId = cipher.Id,
                UserKeyB64 = _userKey,
                Attachments = [new() { File = _sampleTxt }]
            }));

        Assert.Contains("NoopAttachmentStorageService", ex.Message);
        await _cipherRepository.DidNotReceiveWithAnyArgs().UpdateAttachmentAsync(default!);
    }

    [Fact]
    public async Task SeedAsync_ValidThenUnknownSample_WritesNothingAsync()
    {
        var cipher = StubCipher(CreateCipher(_userKey, CipherEncryptionType.UserKey, userId: Guid.NewGuid()));

        await Assert.ThrowsAsync<InvalidOperationException>(() => Scene().SeedAsync(
            new CipherAttachmentScene.Request
            {
                CipherId = cipher.Id,
                UserKeyB64 = _userKey,
                Attachments = [new() { File = _sampleTxt }, new() { File = "does-not-exist.txt" }]
            }));

        // Every file is read and encrypted before the first write, so the valid one is not stored either.
        await AssertNothingWrittenAsync();
    }

    [Fact]
    public async Task SeedAsync_PersonalCipherWithAnotherUsersKey_ThrowsAsync()
    {
        var cipher = StubCipher(CreateCipher(_userKey, CipherEncryptionType.UserKey, userId: Guid.NewGuid()));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Scene().SeedAsync(
            new CipherAttachmentScene.Request
            {
                CipherId = cipher.Id,
                UserKeyB64 = _otherUserKey,
                Attachments = [new() { File = _sampleTxt }]
            }));

        Assert.Contains("does not decrypt", ex.Message);
        Assert.Null(ex.InnerException);
        await AssertNothingWrittenAsync();
    }

    [Fact]
    public async Task SeedAsync_CipherWithoutName_ThrowsBeforeWritingAsync()
    {
        var cipher = StubCipher(CreateCipher(_userKey, CipherEncryptionType.UserKey, userId: Guid.NewGuid()));
        cipher.Data = "{}";

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Scene().SeedAsync(
            new CipherAttachmentScene.Request
            {
                CipherId = cipher.Id,
                UserKeyB64 = _otherUserKey,
                Attachments = [new() { File = _sampleTxt }]
            }));

        Assert.Contains("no encrypted name", ex.Message);
        await AssertNothingWrittenAsync();
    }

    [Fact]
    public async Task SeedAsync_OrganizationCipherWithWrongOrganizationKey_ThrowsAsync()
    {
        var cipher = StubCipher(CreateCipher(_orgKey, CipherEncryptionType.UserKey, organizationId: Guid.NewGuid()));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Scene().SeedAsync(
            new CipherAttachmentScene.Request
            {
                CipherId = cipher.Id,
                OrganizationKeyB64 = RustSdkService.GenerateOrganizationKeys().Key,
                Attachments = [new() { File = _sampleTxt }]
            }));

        Assert.Contains("does not decrypt", ex.Message);
        await AssertNothingWrittenAsync();
    }

    [Fact]
    public async Task SeedAsync_CipherKeyCipherWithAnotherUsersKey_ThrowsBeforeWritingAsync()
    {
        var cipher = StubCipher(CreateCipher(_userKey, CipherEncryptionType.CipherKey, userId: Guid.NewGuid()));

        // The cipher key cannot be unwrapped with the wrong vault key, so encryption fails before any write.
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Scene().SeedAsync(
            new CipherAttachmentScene.Request
            {
                CipherId = cipher.Id,
                UserKeyB64 = _otherUserKey,
                Attachments = [new() { File = _sampleTxt }]
            }));

        Assert.Contains("Pass the key of the cipher's owner", ex.Message);
        // SeederApi reports the inner exception, so a chained one would replace this message in the response.
        Assert.Null(ex.InnerException);
        await AssertNothingWrittenAsync();
    }

    [Fact]
    public async Task SeedAsync_MetadataWriteFails_DeletesUploadedBlobAsync()
    {
        var cipher = StubCipher(CreateCipher(_userKey, CipherEncryptionType.UserKey, userId: Guid.NewGuid()));
        _cipherRepository.UpdateAttachmentAsync(Arg.Any<CipherAttachment>())
            .Returns(Task.FromException(new InvalidOperationException("db down")));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => Scene().SeedAsync(
            new CipherAttachmentScene.Request
            {
                CipherId = cipher.Id,
                UserKeyB64 = _userKey,
                Attachments = [new() { File = _sampleTxt }]
            }));

        Assert.Equal("db down", ex.Message);
        var upload = Assert.Single(_uploads);
        await _storage.Received(1).DeleteAttachmentAsync(
            cipher.Id, Arg.Is<CipherAttachment.MetaData>(m => m.AttachmentId == upload.AttachmentId));
        await _cipherRepository.DidNotReceiveWithAnyArgs().ReplaceAsync(default(Cipher)!);
    }

    private CipherAttachmentScene Scene() => new(_cipherRepository, _storage, _manglerService);

    private Cipher StubCipher(Cipher cipher)
    {
        _stored[cipher.Id] = cipher;
        _cipherRepository.GetByIdAsync(cipher.Id).Returns(_ => _stored[cipher.Id]);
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

    private async Task AssertNothingWrittenAsync()
    {
        await _storage.DidNotReceiveWithAnyArgs().UploadNewAttachmentAsync(default!, default!, default!);
        await _cipherRepository.DidNotReceiveWithAnyArgs().UpdateAttachmentAsync(default!);
        await _cipherRepository.DidNotReceiveWithAnyArgs().ReplaceAsync(default(Cipher)!);
    }
}
