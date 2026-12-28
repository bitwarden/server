using Bit.Core.Vault.Entities;
using Bit.Core.Vault.Enums;
using Bit.Seeder.Models;
using Bit.Seeder.Sdk;

namespace Bit.Seeder.Factories;

internal static class SshKeyCipherSeeder
{
    internal static Cipher Create(VaultCryptoClient vaultCryptoClient, CipherSeed options)
    {

        var cipherView = new CipherViewDto
        {
            OrganizationId = options.OrganizationId,
            Name = options.Name,
            Notes = options.Notes,
            Type = CipherTypes.SshKey,
            // The SDK requires every SSH key field, and callers can leave them out.
            SshKey = new SshKeyViewDto
            {
                PrivateKey = options.SshKey?.PrivateKey ?? string.Empty,
                PublicKey = options.SshKey?.PublicKey ?? string.Empty,
                Fingerprint = options.SshKey?.Fingerprint ?? string.Empty
            },
            Fields = options.Fields,
            Reprompt = (int)options.Reprompt
        };

        var encrypted = CipherEncryption.Encrypt(cipherView, vaultCryptoClient, options.CipherEncryption);
        return CipherEncryption.CreateEntity(encrypted, encrypted.ToSshKeyData(), CipherType.SSHKey, options.OrganizationId, options.UserId);
    }

    /// <summary>
    /// Generates an Ed25519 key, the type that the clients generate. Every call returns a new random key.
    /// </summary>
    internal static SshKeyViewDto GenerateKey()
    {
        using var client = new SeederClient();
        using var sshKeyClient = client.SshKey();
        var key = sshKeyClient.GenerateSshKey(SshKeyAlgorithm.Ed25519);

        return new SshKeyViewDto
        {
            PrivateKey = key.PrivateKey,
            PublicKey = key.PublicKey,
            Fingerprint = key.Fingerprint
        };
    }
}
