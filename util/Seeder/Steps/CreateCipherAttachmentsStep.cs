using Bit.Seeder.Enums;
using Bit.Seeder.Extensions;
using Bit.Seeder.Factories;
using Bit.Seeder.Models;
using Bit.Seeder.Pipeline;

namespace Bit.Seeder.Steps;

/// <summary>
/// Creates attachments for fixture ciphers that declare an <c>attachments</c> array.
/// For each attachment this encrypts the bundled sample body,
/// sets the attachment metadata on the in-memory <see cref="Core.Vault.Entities.Cipher"/> (persisted by
/// the BulkCommitter via <c>Cipher.Attachments</c>), and writes the encrypted blob to attachment storage.
/// </summary>
/// <remarks>
/// A no-op when the fixture declares no attachments. A v2 (cipher-key-wrapped) attachment requires the host
/// cipher to have been created with <see cref="CipherEncryptionType.CipherKey"/> so <c>Cipher.Key</c> is populated.
/// </remarks>
internal sealed class CreateCipherAttachmentsStep : IAsyncStep
{
    private readonly string _fixtureName;
    private readonly bool _personal;

    private CreateCipherAttachmentsStep(string fixtureName, bool personal)
    {
        _fixtureName = fixtureName;
        _personal = personal;
    }

    internal static CreateCipherAttachmentsStep ForOrganization(string fixtureName) =>
        new(fixtureName, personal: false);

    internal static CreateCipherAttachmentsStep ForPersonalVault(string fixtureName) =>
        new(fixtureName, personal: true);

    public async Task ExecuteAsync(SeederContext context)
    {
        var seedFile = context.SeedReader.Read<SeedFile>($"ciphers.{_fixtureName}");
        var itemsWithAttachments = seedFile.Items.Where(i => i.Attachments is { Count: > 0 }).ToList();
        if (itemsWithAttachments.Count == 0)
        {
            return;
        }

        var reader = context.SeedReader;
        var storage = context.AttachmentStorageService;
        storage.ThrowIfNoAttachmentStore();
        using var vaultCryptoClient = _personal
            ? await VaultCryptoClientFactory.CreateForUserAsync(context.Registry.UserDigests[0])
            : await VaultCryptoClientFactory.CreateForOrganizationAsync(
                context.RequireOrganization(), context.RequireOrgKey());
        var cipherLookup = context.Ciphers.ToDictionary(c => c.Id);
        var nameToId = context.Registry.FixtureCipherNameToId;

        var progress = context.Progress;
        var total = itemsWithAttachments.Sum(i => i.Attachments!.Count);
        progress?.Report(new PhaseStarted(SeederPhases.CreatingAttachments, total));

        foreach (var item in itemsWithAttachments)
        {
            if (!nameToId.TryGetValue(item.Name, out var cipherId))
            {
                var available = string.Join(", ", nameToId.Keys.OrderBy(k => k));
                throw new InvalidOperationException(
                    $"Attachment references unknown cipher '{item.Name}'. Available ciphers: {available}");
            }

            var cipher = cipherLookup[cipherId];

            foreach (var attachment in item.Attachments!)
            {
                var version = AttachmentSeeder.ParseVersion(item.Name, attachment.AttachmentVersion);
                var wrappedCipherKey = AttachmentSeeder.WrappedCipherKeyFor(item.Name, version, cipher.Key);

                var fileBytes = reader.ReadBytes(attachment.File);
                var displayName = attachment.FileName ?? attachment.File;

                var (id, meta, blob) = AttachmentSeeder.Create(
                    fileBytes,
                    vaultCryptoClient: vaultCryptoClient,
                    organizationId: cipher.OrganizationId,
                    wrappedCipherKey: wrappedCipherKey,
                    fileName: displayName,
                    version: version);

                cipher.AddAttachment(id, meta);

                using var stream = new MemoryStream(blob);
                await storage.UploadNewAttachmentAsync(stream, cipher, meta);

                progress?.Report(new PhaseAdvanced(SeederPhases.CreatingAttachments, 1));
            }
        }

        progress?.Report(new PhaseCompleted(SeederPhases.CreatingAttachments));
    }
}
