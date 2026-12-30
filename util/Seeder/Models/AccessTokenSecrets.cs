using System.Security.Cryptography;
using Bit.Core.Utilities;

namespace Bit.Seeder.Models;

internal sealed class AccessTokenSecrets
{
    private const int _clientSecretLength = 30;

    private const int _encryptionKeyByteLength = 16;

    internal required string ClientSecret { get; init; }

    internal required string EncryptionKeyB64 { get; init; }

    internal static AccessTokenSecrets Generate() => new()
    {
        ClientSecret = CoreHelpers.SecureRandomString(_clientSecretLength),
        EncryptionKeyB64 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(_encryptionKeyByteLength))
    };

    internal string ToToken(Guid apiKeyId) => $"0.{apiKeyId}.{ClientSecret}:{EncryptionKeyB64}";
}
