using Bit.Core.Utilities;
using Bit.Seeder.Sdk;
using Collection = Bit.Core.Entities.Collection;
using CollectionType = Bit.Seeder.Sdk.CollectionType;

namespace Bit.Seeder.Factories;

internal static class CollectionSeeder
{
    internal static Collection Create(Guid organizationId, VaultCryptoClient vaultCrypto, string name)
    {
        return new Collection
        {
            Id = CombGuid.Generate(),
            OrganizationId = organizationId,
            Name = EncryptName(organizationId, vaultCrypto, name),
            CreationDate = DateTime.UtcNow,
            RevisionDate = DateTime.UtcNow
        };
    }

    internal static string EncryptName(
        Guid organizationId,
        VaultCryptoClient vaultCrypto,
        string name,
        CollectionType type = CollectionType.SharedCollection)
    {
        return vaultCrypto.EncryptCollection(new CollectionView(
            Id: null,
            OrganizationId: organizationId.ToString(),
            Name: name,
            ExternalId: null,
            HidePasswords: false,
            ReadOnly: false,
            Manage: false,
            Type: type)).Name;
    }
}
