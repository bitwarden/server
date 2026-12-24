using System.Text.Json.Serialization;

namespace Bit.Seeder.Models;

/// <summary>
/// An access token of a seeded machine account.
/// Property names are fixed, so every serializer configuration writes the same JSON.
/// </summary>
public record SeededAccessToken
{
    /// <summary>
    /// The machine account's plaintext name.
    /// </summary>
    [JsonPropertyName("machineAccount")]
    public required string MachineAccount { get; init; }

    /// <summary>
    /// The token's plaintext name.
    /// </summary>
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    /// <summary>
    /// The token string a Secrets Manager client such as <c>bws</c> authenticates with. The server stores only a
    /// hash of its client secret, so it can't be read back later.
    /// </summary>
    [JsonPropertyName("token")]
    public required string Token { get; init; }
}
