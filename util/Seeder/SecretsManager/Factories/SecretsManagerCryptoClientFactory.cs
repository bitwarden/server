using Bit.Core.AdminConsole.Entities;
using Bit.Seeder.Extensions;
using Bit.Seeder.Sdk;

namespace Bit.Seeder.SecretsManager.Factories;

/// <summary>
/// Creates clients that encrypt Secrets Manager data with the key of one organization.
/// </summary>
internal static class SecretsManagerCryptoClientFactory
{
    internal static async Task<SecretsManagerCryptoClient> CreateAsync(Organization organization, string organizationKey)
    {
        using var client = new SeederClient();
        await client.LoadOrganizationKeysAsync(organization, organizationKey);
        return client.SecretsManagerCrypto();
    }
}
