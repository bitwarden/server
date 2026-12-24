using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.Utilities;
using Bit.RustSDK;
using Bit.Seeder.Models;

namespace Bit.Seeder.Factories;

internal static class AccessTokenSeeder
{
    internal static ApiKey Create(
        string organizationKeyB64, Guid serviceAccountId, string name, AccessTokenSecrets secrets)
    {
        var derivedKeyB64 = RustSdkService.DeriveAccessTokenKey(secrets.EncryptionKeyB64);

        var payload = JsonSerializer.Serialize(new AccessTokenPayload { EncryptionKey = organizationKeyB64 });

        return new ApiKey
        {
            Id = CombGuid.Generate(),
            ServiceAccountId = serviceAccountId,
            Name = RustSdkService.EncryptString(name, organizationKeyB64),
            ClientSecretHash = HashClientSecret(secrets.ClientSecret),
            Scope = "[\"api.secrets\"]",
            EncryptedPayload = RustSdkService.EncryptString(payload, derivedKeyB64),
            Key = RustSdkService.EncryptString(derivedKeyB64, organizationKeyB64)
        };
    }

    private static string HashClientSecret(string clientSecret)
    {
        return Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(clientSecret)));
    }

    private sealed class AccessTokenPayload
    {
        [System.Text.Json.Serialization.JsonPropertyName("encryptionKey")]
        public required string EncryptionKey { get; init; }
    }
}
