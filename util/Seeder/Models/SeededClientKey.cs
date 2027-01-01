using System.Text.Json.Serialization;

namespace Bit.Seeder.Models;

/// <summary>
/// The decrypted organization key of a provider's client.
/// Property names are fixed, so every serializer configuration writes the same JSON.
/// </summary>
public record SeededClientKey
{
    [JsonPropertyName("organizationId")]
    public required Guid OrganizationId { get; init; }

    /// <summary>
    /// The decrypted organization key, base64 encoded.
    /// </summary>
    [JsonPropertyName("organizationKeyB64")]
    public required string OrganizationKeyB64 { get; init; }
}
