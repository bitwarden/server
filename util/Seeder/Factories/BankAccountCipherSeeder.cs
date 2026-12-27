using Bit.Core.Vault.Entities;
using Bit.Core.Vault.Enums;
using Bit.Seeder.Models;
using Bit.Seeder.Sdk;

namespace Bit.Seeder.Factories;

internal static class BankAccountCipherSeeder
{
    internal static Cipher Create(VaultCryptoClient vaultCryptoClient, CipherSeed options)
    {
        var cipherView = new CipherViewDto
        {
            OrganizationId = options.OrganizationId,
            Name = options.Name,
            Notes = options.Notes,
            Type = CipherTypes.BankAccount,
            BankAccount = options.BankAccount,
            Fields = options.Fields,
            Reprompt = (int)options.Reprompt
        };

        var encrypted = CipherEncryption.Encrypt(cipherView, vaultCryptoClient, options.CipherEncryption);
        return CipherEncryption.CreateEntity(encrypted, encrypted.ToBankAccountData(), CipherType.BankAccount, options.OrganizationId, options.UserId);
    }
}
