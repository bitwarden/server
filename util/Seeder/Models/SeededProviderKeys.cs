using System.Text.Json.Serialization;

namespace Bit.Seeder.Models;

/// <summary>
/// The decrypted keys of a seeded provider and its client organizations.
/// Property names are fixed, so every serializer configuration writes the same JSON.
/// </summary>
public record SeededProviderKeys
{
    [JsonPropertyName("providerId")]
    public required Guid ProviderId { get; init; }

    /// <summary>
    /// The decrypted provider key, base64 encoded, or null for a Reseller, which has none.
    /// </summary>
    [JsonPropertyName("providerKeyB64")]
    public required string? ProviderKeyB64 { get; init; }

    [JsonPropertyName("clients")]
    public required IReadOnlyList<SeededClientKey> Clients { get; init; }
}
