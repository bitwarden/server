using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Bit.Core.Services;
using Bit.Core.Vault.Entities;
using Bit.Core.Vault.Models.Data;
using Bit.Core.Vault.Repositories;
using Bit.Core.Vault.Services;
using Bit.RustSDK;
using Bit.Seeder.Enums;
using Bit.Seeder.Factories;
using Bit.Seeder.Services;

namespace Bit.Seeder.Scenes;

/// <summary>
/// Attaches encrypted files to an existing cipher of any type, personal or organization-owned. Seed the
/// cipher with a cipher scene first, then pass its id here.
/// </summary>
/// <remarks>
/// The attachment scheme follows the host cipher so clients can always decrypt it: v2 (attachment key
/// wrapped by the cipher key) when the cipher has its own item key, otherwise v1 (wrapped by the vault key).
/// File bodies are the bundled samples under <c>Seeds/attachments</c>.
/// </remarks>
public class CipherAttachmentScene(
    ICipherRepository cipherRepository,
    IAttachmentStorageService attachmentStorageService,
    IManglerService manglerService)
    : IScene<CipherAttachmentScene.Request, CipherAttachmentScene.Result>
{
    public class Request
    {
        [Required]
        public required Guid CipherId { get; set; }
        /// <summary>The owner's user key. Required when the cipher is personal.</summary>
        public string? UserKeyB64 { get; set; }
        /// <summary>The organization key. Required when the cipher is organization-owned.</summary>
        public string? OrganizationKeyB64 { get; set; }
        [Required]
        [MinLength(1)]
        public required IEnumerable<AttachmentRequest> Attachments { get; set; }

        public class AttachmentRequest
        {
            /// <summary>Name of a bundled sample file, for example <c>mock-seeder-data-recovery-codes-1.txt</c>.</summary>
            [Required]
            public required string File { get; set; }
            /// <summary>Display name shown in the vault. Defaults to <see cref="File"/>.</summary>
            public string? FileName { get; set; }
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

    public async Task<SceneResult<Result>> SeedAsync(Request request)
    {
        var attachments = request.Attachments?.ToList() ?? [];
        if (attachments.Count == 0)
        {
            throw new InvalidOperationException("At least one attachment is required.");
        }

        if (attachmentStorageService is NoopAttachmentStorageService)
        {
            throw new InvalidOperationException(
                "Attachments require a configured attachment store, but IAttachmentStorageService resolved to " +
                "NoopAttachmentStorageService (no attachment:connectionString or attachment:baseDirectory). " +
                "Configure attachment storage before seeding attachments.");
        }

        var cipher = await cipherRepository.GetByIdAsync(request.CipherId)
            ?? throw new InvalidOperationException($"Cipher {request.CipherId} not found.");

        var vaultKey = cipher.OrganizationId.HasValue ? request.OrganizationKeyB64 : request.UserKeyB64;
        if (string.IsNullOrEmpty(vaultKey))
        {
            throw new InvalidOperationException(cipher.OrganizationId.HasValue
                ? $"Cipher {cipher.Id} belongs to an organization. Pass OrganizationKeyB64."
                : $"Cipher {cipher.Id} is a personal cipher. Pass UserKeyB64.");
        }

        var hasCipherKey = !string.IsNullOrEmpty(cipher.Key);
        if (!hasCipherKey)
        {
            // A cipher key is unwrapped with the vault key during encryption, so a wrong key fails there. Without
            // one, nothing would notice, and the attachments would be undecryptable in the vault.
            ThrowIfKeyDoesNotOpenCipher(cipher, vaultKey);
        }

        // Read and encrypt every file before the first write, so a bad entry rejects the whole request.
        var prepared = PrepareAttachments(cipher.Id, attachments, vaultKey, hasCipherKey ? cipher.Key : null);

        foreach (var (id, meta, blob, _) in prepared)
        {
            // Same order as CipherService.CreateAttachmentAsync: write the blob, then record the metadata.
            using (var stream = new MemoryStream(blob))
            {
                await attachmentStorageService.UploadNewAttachmentAsync(stream, cipher, meta);
            }

            try
            {
                await cipherRepository.UpdateAttachmentAsync(new CipherAttachment
                {
                    Id = cipher.Id,
                    UserId = cipher.UserId,
                    OrganizationId = cipher.OrganizationId,
                    AttachmentId = id,
                    AttachmentData = JsonSerializer.Serialize(meta)
                });
            }
            catch
            {
                // Not transactional: remove the blob so no file is left without metadata pointing to it.
                await attachmentStorageService.DeleteAttachmentAsync(cipher.Id, meta);
                throw;
            }
        }

        // Cipher_UpdateAttachment only bumps the account revision date. Like CipherService, also move the
        // cipher's own revision date. Re-read first: the replace writes the whole row, and the copy loaded
        // above predates the attachments just added.
        var current = await cipherRepository.GetByIdAsync(cipher.Id)
            ?? throw new InvalidOperationException($"Cipher {cipher.Id} was deleted while attachments were added.");
        current.RevisionDate = DateTime.UtcNow;
        await cipherRepository.ReplaceAsync(current);

        var results = prepared
            .Select(p => new Result.AttachmentResult { AttachmentId = p.Id, FileName = p.FileName, Size = p.Meta.Size })
            .ToList();

        return new SceneResult<Result>(
            result: new Result { CipherId = cipher.Id, Attachments = results },
            mangleMap: manglerService.GetMangleMap());
    }

    private static List<(string Id, CipherAttachment.MetaData Meta, byte[] Blob, string FileName)> PrepareAttachments(
        Guid cipherId, IEnumerable<Request.AttachmentRequest> attachments, string vaultKey, string? wrappedCipherKey)
    {
        var version = wrappedCipherKey is null ? AttachmentSchemeType.V1 : AttachmentSchemeType.V2;
        var reader = new SeedReader();

        return attachments.Select(attachment =>
        {
            var displayName = string.IsNullOrWhiteSpace(attachment.FileName) ? attachment.File : attachment.FileName;
            var fileBytes = reader.ReadBytes(attachment.File);
            try
            {
                var (id, meta, blob) = AttachmentSeeder.Create(
                    fileBytes,
                    vaultKey: vaultKey,
                    wrappedCipherKey: wrappedCipherKey,
                    fileName: displayName,
                    version: version);
                return (id, meta, blob, displayName);
            }
            catch (RustSdkException ex)
            {
                // With a cipher key, a wrong vault key fails here when the cipher key is unwrapped.
                // Not chained: SceneExecutor reports the inner exception, which would hide this message.
                throw new InvalidOperationException(
                    $"Could not encrypt '{attachment.File}' for cipher {cipherId} ({ex.Message}). " +
                    "Pass the key of the cipher's owner.");
            }
        }).ToList();
    }

    /// <summary>Decrypts the cipher's encrypted name with <paramref name="vaultKey"/> to prove it is the owner's key.</summary>
    private static void ThrowIfKeyDoesNotOpenCipher(Cipher cipher, string vaultKey)
    {
        // Without a name there is nothing to check the key against, and an unchecked wrong key would leave the
        // attachments undecryptable. Reject rather than skip.
        var encryptedName = ReadEncryptedName(cipher.Data)
            ?? throw new InvalidOperationException(
                $"Cipher {cipher.Id} has no encrypted name to verify the supplied key against.");

        try
        {
            RustSdkService.DecryptString(encryptedName, vaultKey);
        }
        catch (RustSdkException)
        {
            // Not chained: SceneExecutor reports the inner exception, which would hide this message.
            throw new InvalidOperationException(
                $"The supplied key does not decrypt cipher {cipher.Id}. Pass the key of the cipher's owner.");
        }
    }

    private static string? ReadEncryptedName(string? data)
    {
        if (string.IsNullOrEmpty(data))
        {
            return null;
        }

        using var document = JsonDocument.Parse(data);
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (property.Name.Equals("name", StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind == JsonValueKind.String)
            {
                return property.Value.GetString();
            }
        }

        return null;
    }
}
