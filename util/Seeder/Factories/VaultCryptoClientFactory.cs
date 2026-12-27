using Bit.Core.AdminConsole.Entities;
using Bit.Core.Entities;
using Bit.Seeder.Extensions;
using Bit.Seeder.Pipeline;
using Bit.Seeder.Sdk;

namespace Bit.Seeder.Factories;

/// <summary>
/// Creates clients that encrypt vault data with the keys of one user or one organization.
/// </summary>
internal static class VaultCryptoClientFactory
{
    internal static async Task<VaultCryptoClient> CreateForOrganizationAsync(Organization organization, string organizationKey)
    {
        using var client = new SeederClient();
        await client.LoadOrganizationKeysAsync(organization, organizationKey);
        return client.VaultCrypto();
    }

    /// <summary>
    /// Accepts a user with an unreadable private key, because vault encryption uses the user key only and
    /// <see cref="Scenes.SingleUserScene"/> can seed a corrupted private key. A wrong user key therefore returns no error.
    /// </summary>
    internal static async Task<VaultCryptoClient> CreateForUserAsync(User user, string userKey)
    {
        using var client = new SeederClient();
        await client.LoadUserKeysAsync(user.Id, user.PrivateKey, userKey, allowUnreadablePrivateKey: true);
        return client.VaultCrypto();
    }

    internal static async Task<VaultCryptoClient> CreateForUserAsync(EntityRegistry.UserDigest user)
    {
        using var client = new SeederClient();
        await client.LoadUserKeysAsync(user.UserId, user.WrappedPrivateKey, user.SymmetricKey);
        return client.VaultCrypto();
    }
}
