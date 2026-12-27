using System.Text.Json.Nodes;
using Bit.Core.Vault.Entities;
using Bit.Seeder.Sdk;

namespace Bit.SeederApi.IntegrationTest.Crypto;

internal static class VaultCryptoClientExtensions
{
    internal static JsonNode Decrypt(this VaultCryptoClient vaultCryptoClient, Cipher cipher) =>
        JsonNode.Parse(vaultCryptoClient.DecryptCipher(ServerResponses.ForCipher(cipher)))!;
}
