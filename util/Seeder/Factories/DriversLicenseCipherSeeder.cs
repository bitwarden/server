using Bit.Core.Vault.Entities;
using Bit.Core.Vault.Enums;
using Bit.Seeder.Models;
using Bit.Seeder.Sdk;

namespace Bit.Seeder.Factories;

internal static class DriversLicenseCipherSeeder
{
    internal static Cipher Create(VaultCryptoClient vaultCryptoClient, CipherSeed options)
    {
        var cipherView = new CipherViewDto
        {
            OrganizationId = options.OrganizationId,
            Name = options.Name,
            Notes = options.Notes,
            Type = CipherTypes.DriversLicense,
            DriversLicense = options.DriversLicense,
            Fields = options.Fields,
            Reprompt = (int)options.Reprompt
        };

        var encrypted = CipherEncryption.Encrypt(cipherView, vaultCryptoClient, options.CipherEncryption);
        return CipherEncryption.CreateEntity(encrypted, encrypted.ToDriversLicenseData(), CipherType.DriversLicense, options.OrganizationId, options.UserId);
    }
}
