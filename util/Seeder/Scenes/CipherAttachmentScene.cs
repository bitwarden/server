using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Bit.Core.Services;
using Bit.Core.Vault.Models.Data;
using Bit.Core.Vault.Repositories;
using Bit.Core.Vault.Services;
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
        var version = hasCipherKey ? AttachmentSchemeType.V2 : AttachmentSchemeType.V1;
        var reader = new SeedReader();
        var results = new List<Result.AttachmentResult>(attachments.Count);

        foreach (var attachment in attachments)
        {
            var displayName = string.IsNullOrWhiteSpace(attachment.FileName) ? attachment.File : attachment.FileName;
            var (id, meta, blob) = AttachmentSeeder.Create(
                reader.ReadBytes(attachment.File),
                vaultKey: vaultKey,
                wrappedCipherKey: hasCipherKey ? cipher.Key : null,
                fileName: displayName,
                version: version);

            // Same order as CipherService.CreateAttachmentAsync: write the blob, then record the metadata.
            using (var stream = new MemoryStream(blob))
            {
                await attachmentStorageService.UploadNewAttachmentAsync(stream, cipher, meta);
            }

            await cipherRepository.UpdateAttachmentAsync(new CipherAttachment
            {
                Id = cipher.Id,
                UserId = cipher.UserId,
                OrganizationId = cipher.OrganizationId,
                AttachmentId = id,
                AttachmentData = JsonSerializer.Serialize(meta)
            });
            // Keep the in-memory row in step with the database so the replace below cannot drop attachments.
            cipher.AddAttachment(id, meta);

            results.Add(new Result.AttachmentResult { AttachmentId = id, FileName = displayName, Size = meta.Size });
        }

        // Cipher_UpdateAttachment only bumps the account revision date. Like CipherService, also move the
        // cipher's own revision date so clients see the item changed.
        cipher.RevisionDate = DateTime.UtcNow;
        await cipherRepository.ReplaceAsync(cipher);

        return new SceneResult<Result>(
            result: new Result { CipherId = cipher.Id, Attachments = results },
            mangleMap: manglerService.GetMangleMap());
    }
}
