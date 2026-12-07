using Bit.Core.Utilities;
using Bit.Core.Vault.Models.Data;
using Bit.RustSDK;
using Bit.Seeder.Enums;

namespace Bit.Seeder.Factories;

/// <summary>
/// Encrypts a single attachment (via the Rust FFI) and produces the server-side metadata plus the
/// EncArrayBuffer blob to be written to attachment storage.
/// </summary>
internal static class AttachmentSeeder
{
    internal static (string Id, CipherAttachment.MetaData Meta, byte[] Blob) Create(
        byte[] fileBytes,
        string vaultKey,
        string? wrappedCipherKey,
        string fileName,
        AttachmentSchemeType version)
    {
        var encrypted = RustSdkService.EncryptAttachment(fileBytes, vaultKey, wrappedCipherKey, fileName, (uint)version);

        // Matches the production attachment id (see CipherService.CreateAttachmentAsync).
        var id = CoreHelpers.SecureRandomString(32, upper: false, special: false);

        var meta = new CipherAttachment.MetaData
        {
            // Set explicitly: AddAttachment does not populate it, and the storage service uses it for the blob path.
            AttachmentId = id,
            FileName = encrypted.FileName,
            Key = encrypted.Key,
            Size = encrypted.Size,
        };

        return (id, meta, encrypted.Data);
    }

    internal static AttachmentSchemeType ParseVersion(string cipherName, string value) => value switch
    {
        "v0" => AttachmentSchemeType.V0,
        "v1" => AttachmentSchemeType.V1,
        "v2" => AttachmentSchemeType.V2,
        _ => throw new InvalidOperationException(
            $"Cipher '{cipherName}' declares invalid attachmentVersion '{value}'. Expected \"v0\", \"v1\", or \"v2\".")
    };

    internal static AttachmentSchemeType DefaultVersionFor(string? cipherKey) =>
        string.IsNullOrEmpty(cipherKey) ? AttachmentSchemeType.V1 : AttachmentSchemeType.V2;

    internal static string? WrappedCipherKeyFor(string cipherName, AttachmentSchemeType version, string? cipherKey)
    {
        var hasCipherKey = !string.IsNullOrEmpty(cipherKey);
        return version switch
        {
            AttachmentSchemeType.V2 when hasCipherKey => cipherKey,
            AttachmentSchemeType.V2 => throw new InvalidOperationException(
                $"Cipher '{cipherName}' has a v2 (cipher-key-wrapped) attachment but no cipher key. " +
                "Seed the cipher with a cipher key (fixture \"cipherEncryption\": \"cipherKey\", or scene \"useCipherKey\": true)."),
            _ when hasCipherKey => throw new InvalidOperationException(
                $"Cipher '{cipherName}' has a {version.ToString().ToLowerInvariant()} attachment but uses a cipher key, " +
                "so clients could not decrypt it. Use attachmentVersion \"v2\" for cipher-key ciphers."),
            _ => null
        };
    }
}
