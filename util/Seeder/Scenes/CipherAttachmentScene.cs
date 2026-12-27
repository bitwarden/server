using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Bit.Core.Enums;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Core.Utilities;
using Bit.Core.Vault.Entities;
using Bit.Core.Vault.Enums;
using Bit.Core.Vault.Models.Data;
using Bit.Core.Vault.Repositories;
using Bit.Seeder.Extensions;
using Bit.Seeder.Factories;
using Bit.Seeder.Sdk;
using Bit.Seeder.Services;

namespace Bit.Seeder.Scenes;

/// <summary>
/// Attaches encrypted sample files to an existing personal or organization cipher.
/// </summary>
public class CipherAttachmentScene(
    ICipherRepository cipherRepository,
    IUserRepository userRepository,
    IOrganizationRepository organizationRepository,
    IAttachmentStorageService attachmentStorageService,
    IManglerService manglerService)
    : IScene<CipherAttachmentScene.Request, CipherAttachmentScene.Result>
{
    public class Request
    {
        [Required]
        public required Guid CipherId { get; set; }
        public string? UserKey { get; set; }
        public string? OrganizationKey { get; set; }
        [Required]
        [MinLength(1)]
        public required IEnumerable<AttachmentRequest> Attachments { get; set; }

        public class AttachmentRequest
        {
            [Required]
            public required string File { get; set; }
            public string? FileName { get; set; }
            public string? AttachmentVersion { get; set; }
        }
    }

    public class Result
    {
        public required Guid CipherId { get; init; }
        public required IEnumerable<AttachmentResult> Attachments { get; init; }

        public class AttachmentResult
        {
            public required string AttachmentId { get; init; }
            public required string FileName { get; init; }
            public required long Size { get; init; }
        }
    }

    private record EncryptedName(string? Name);

    private record PreparedAttachment(string Id, CipherAttachment.MetaData Meta, byte[] Blob, string FileName);

    public async Task<SceneResult<Result>> SeedAsync(Request request)
    {
        attachmentStorageService.ThrowIfNoAttachmentStore();
        var cipher = await cipherRepository.GetCipherOrThrowAsync(request.CipherId);

        using var vaultCryptoClient = await CreateVaultCryptoClientAsync(cipher, RequireVaultKey(cipher, request));
        if (string.IsNullOrEmpty(cipher.Key))
        {
            ThrowIfKeyDoesNotOpenCipher(cipher, vaultCryptoClient);
        }

        var prepared = request.Attachments.Select(a => Prepare(cipher, a, vaultCryptoClient)).ToList();
        foreach (var attachment in prepared)
        {
            await SaveAsync(cipher, attachment);
        }

        await TouchRevisionDateAsync(cipher.Id);

        var results = prepared
            .Select(p => new Result.AttachmentResult { AttachmentId = p.Id, FileName = p.FileName, Size = p.Meta.Size })
            .ToList();

        return new SceneResult<Result>(
            result: new Result { CipherId = cipher.Id, Attachments = results },
            mangleMap: manglerService.GetMangleMap());
    }

    private static string RequireVaultKey(Cipher cipher, Request request)
    {
        var vaultKey = cipher.OrganizationId.HasValue ? request.OrganizationKey : request.UserKey;
        if (string.IsNullOrEmpty(vaultKey))
        {
            throw new InvalidOperationException(cipher.OrganizationId.HasValue
                ? $"Cipher {cipher.Id} belongs to an organization. Pass OrganizationKey."
                : $"Cipher {cipher.Id} is a personal cipher. Pass UserKey.");
        }

        return vaultKey;
    }

    private async Task<VaultCryptoClient> CreateVaultCryptoClientAsync(Cipher cipher, string vaultKey)
    {
        if (cipher.OrganizationId is { } organizationId)
        {
            return await organizationRepository.CreateVaultCryptoClientOrThrowAsync(organizationId, vaultKey);
        }

        var user = await userRepository.GetByIdAsync(cipher.UserId!.Value)
            ?? throw new InvalidOperationException($"User {cipher.UserId} not found.");
        return await VaultCryptoClientFactory.CreateForUserAsync(user, vaultKey);
    }

    private static PreparedAttachment Prepare(Cipher cipher, Request.AttachmentRequest attachment, VaultCryptoClient vaultCryptoClient)
    {
        var cipherName = cipher.Id.ToString();
        var version = attachment.AttachmentVersion is null
            ? AttachmentSeeder.DefaultVersionFor(cipher.Key)
            : AttachmentSeeder.ParseVersion(cipherName, attachment.AttachmentVersion);
        var wrappedCipherKey = AttachmentSeeder.WrappedCipherKeyFor(cipherName, version, cipher.Key);
        var displayName = string.IsNullOrWhiteSpace(attachment.FileName) ? attachment.File : attachment.FileName;
        var fileBytes = new SeedReader().ReadBytes(attachment.File);

        try
        {
            var (id, meta, blob) = AttachmentSeeder.Create(
                fileBytes, vaultCryptoClient, cipher.OrganizationId, wrappedCipherKey, displayName, version);
            return new PreparedAttachment(id, meta, blob, displayName);
        }
        catch (VaultCryptoException ex)
        {
            throw WrongKey($"Could not encrypt '{attachment.File}' for cipher {cipher.Id} ({ex.Message}).");
        }
    }

    private Task SaveAsync(Cipher cipher, PreparedAttachment attachment) =>
        attachmentStorageService.FileUploadType == FileUploadType.Azure
            ? SaveToAzureAsync(cipher, attachment)
            : SaveToStoreAsync(cipher, attachment);

    private async Task SaveToStoreAsync(Cipher cipher, PreparedAttachment attachment)
    {
        using (var stream = new MemoryStream(attachment.Blob))
        {
            await attachmentStorageService.UploadNewAttachmentAsync(stream, cipher, attachment.Meta);
        }

        try
        {
            await SaveMetadataAsync(cipher, attachment);
        }
        catch
        {
            await attachmentStorageService.DeleteAttachmentAsync(cipher.Id, attachment.Meta);
            throw;
        }
    }

    private async Task SaveToAzureAsync(Cipher cipher, PreparedAttachment attachment)
    {
        attachment.Meta.Validated = false;
        var uploadUrl = await attachmentStorageService.GetAttachmentUploadUrlAsync(cipher, attachment.Meta);
        await SaveMetadataAsync(cipher, attachment);

        try
        {
            using var stream = new MemoryStream(attachment.Blob);
            await new BlobClient(new Uri(uploadUrl)).UploadAsync(stream, new BlobUploadOptions
            {
                HttpHeaders = new BlobHttpHeaders
                {
                    ContentDisposition = $"attachment; filename=\"{attachment.Id}\""
                }
            });
        }
        catch
        {
            await cipherRepository.DeleteAttachmentAsync(cipher.Id, attachment.Id);
            await attachmentStorageService.DeleteAttachmentAsync(cipher.Id, attachment.Meta);
            throw;
        }
    }

    private Task SaveMetadataAsync(Cipher cipher, PreparedAttachment attachment) =>
        cipherRepository.UpdateAttachmentAsync(new CipherAttachment
        {
            Id = cipher.Id,
            UserId = cipher.UserId,
            OrganizationId = cipher.OrganizationId,
            AttachmentId = attachment.Id,
            AttachmentData = JsonSerializer.Serialize(attachment.Meta)
        });

    private async Task TouchRevisionDateAsync(Guid cipherId)
    {
        var current = await cipherRepository.GetCipherOrThrowAsync(cipherId);
        current.RevisionDate = DateTime.UtcNow;
        await cipherRepository.ReplaceAsync(current);
    }

    private static void ThrowIfKeyDoesNotOpenCipher(Cipher cipher, VaultCryptoClient vaultCryptoClient)
    {
        var encryptedName = (string.IsNullOrEmpty(cipher.Data)
                ? null
                : JsonSerializer.Deserialize<EncryptedName>(cipher.Data, JsonHelpers.IgnoreCase)?.Name)
            ?? throw new InvalidOperationException(
                $"Cipher {cipher.Id} has no encrypted name to verify the supplied key against.");

        try
        {
            // The name is enough to check the key, so the cipher is sent as a secure note without its other fields.
            vaultCryptoClient.DecryptCipher(JsonSerializer.Serialize(new
            {
                organizationId = cipher.OrganizationId,
                type = (int)CipherType.SecureNote,
                name = encryptedName,
                secureNote = new { type = 0 },
                creationDate = cipher.CreationDate.ToUniversalTime(),
                revisionDate = cipher.RevisionDate.ToUniversalTime()
            }));
        }
        catch (VaultCryptoException.DecryptionFailed)
        {
            throw WrongKey($"The supplied key does not decrypt cipher {cipher.Id}.");
        }
    }

    private static InvalidOperationException WrongKey(string detail) =>
        new($"{detail} Pass the key of the cipher's owner.");
}
