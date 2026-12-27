using Bit.Core.Utilities;
using Bit.Core.Vault.Entities;
using Bit.Seeder.Sdk;

namespace Bit.Seeder.Factories;

internal static class FolderSeeder
{
    internal static Folder Create(Guid userId, VaultCryptoClient vaultCrypto, string name)
    {
        return new Folder
        {
            Id = CombGuid.Generate(),
            UserId = userId,
            Name = vaultCrypto.EncryptFolder(new FolderAddEditRequest(name)).Name
        };
    }
}
