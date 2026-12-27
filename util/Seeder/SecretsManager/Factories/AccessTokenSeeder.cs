using System.Security.Cryptography;
using System.Text;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.Utilities;
using Bit.Seeder.Sdk;

namespace Bit.Seeder.SecretsManager.Factories;

internal static class AccessTokenSeeder
{
    private const int _clientSecretLength = 30;

    /// <summary>
    /// Builds a Secrets Manager access-token <see cref="ApiKey"/> for a service account, plus the two
    /// plaintext pieces needed to assemble the token string. The final token
    /// (<c>0.{apiKeyId}.{clientSecret}:{encryptionKeyB64}</c>) is assembled by the caller after
    /// persistence, because the repository regenerates the Id on create.
    /// </summary>
    internal static (ApiKey ApiKey, string ClientSecret, string EncryptionKeyB64) Create(
        Guid organizationId, SecretsManagerCryptoClient secretsManagerCryptoClient, Guid serviceAccountId, string name)
    {
        var accessToken = secretsManagerCryptoClient.MakeAccessToken(organizationId.ToString(), name);
        var clientSecret = CoreHelpers.SecureRandomString(_clientSecretLength);

        var apiKey = new ApiKey
        {
            Id = CombGuid.Generate(),
            ServiceAccountId = serviceAccountId,
            Name = accessToken.Request.Name,
            ClientSecretHash = HashClientSecret(clientSecret),
            Scope = "[\"api.secrets\"]",
            EncryptedPayload = accessToken.Request.EncryptedPayload,
            Key = accessToken.Request.Key
        };

        return (apiKey, clientSecret, accessToken.EncryptionKey);
    }

    private static string HashClientSecret(string clientSecret)
    {
        return Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(clientSecret)));
    }
}
