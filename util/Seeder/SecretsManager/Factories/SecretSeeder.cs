using System.Text.Json;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.Utilities;
using Bit.Seeder.Sdk;

namespace Bit.Seeder.SecretsManager.Factories;

internal static class SecretSeeder
{
    internal static Secret Create(
        Guid organizationId,
        SecretsManagerCryptoClient secretsManagerCryptoClient,
        string key,
        string? value,
        string? note,
        IEnumerable<Guid>? projectIds)
    {
        var request = secretsManagerCryptoClient.EncryptSecret(new SecretCreateRequest(
            OrganizationId: organizationId.ToString(),
            Key: key,
            Value: value ?? string.Empty,
            Note: note ?? string.Empty,
            ProjectIds: null));
        var encrypted = JsonSerializer.Deserialize<EncryptedSecret>(request, JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("The SDK returned an empty secret.");

        return new Secret
        {
            Id = CombGuid.Generate(),
            OrganizationId = organizationId,
            Key = encrypted.Key,
            Value = encrypted.Value,
            Note = encrypted.Note,
            Projects = projectIds?
                .Select(id => new Project { Id = id, OrganizationId = organizationId })
                .ToList()
        };
    }

    private sealed record EncryptedSecret
    {
        public required string Key { get; init; }
        public required string Value { get; init; }
        public required string Note { get; init; }
    }
}
