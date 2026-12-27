using Bit.Core.SecretsManager.Entities;
using Bit.Core.Utilities;
using Bit.Seeder.Sdk;

namespace Bit.Seeder.SecretsManager.Factories;

internal static class ServiceAccountSeeder
{
    internal static ServiceAccount Create(
        Guid organizationId, SecretsManagerCryptoClient secretsManagerCryptoClient, string name)
    {
        var encrypted = secretsManagerCryptoClient.EncryptServiceAccount(
            new ServiceAccountCreateRequest(OrganizationId: organizationId.ToString(), Name: name));

        return new ServiceAccount
        {
            Id = CombGuid.Generate(),
            OrganizationId = organizationId,
            Name = encrypted.Name
        };
    }
}
