using Bit.Core.SecretsManager.Entities;
using Bit.Core.Utilities;
using Bit.Seeder.Sdk;

namespace Bit.Seeder.SecretsManager.Factories;

internal static class ProjectSeeder
{
    internal static Project Create(Guid organizationId, SecretsManagerCryptoClient secretsManagerCryptoClient, string name)
    {
        var encrypted = secretsManagerCryptoClient.EncryptProject(
            new ProjectCreateRequest(OrganizationId: organizationId.ToString(), Name: name));

        return new Project
        {
            Id = CombGuid.Generate(),
            OrganizationId = organizationId,
            Name = encrypted.Name
        };
    }
}
