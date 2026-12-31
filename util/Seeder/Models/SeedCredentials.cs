using System.Text.Json.Serialization;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.Entities;

namespace Bit.Seeder.Models;

public record SeedCredentials
{
    /// <summary>
    /// The organization API key credentials, or null when the run has no organization, seeds a provider, or the
    /// organization has no API access.
    /// </summary>
    [JsonPropertyName("organizationApi")]
    public required OrganizationApiCredentials? OrganizationApi { get; init; }

    /// <summary>
    /// The decrypted organization key, base64 encoded, or null when the run has no organization or seeds a
    /// provider.
    /// </summary>
    [JsonPropertyName("organizationKeyB64")]
    public required string? OrganizationKeyB64 { get; init; }

    [JsonPropertyName("users")]
    public required IReadOnlyList<SeededUserCredentials> Users { get; init; }

    /// <summary>
    /// The access tokens of every seeded machine account, empty when the run has none.
    /// </summary>
    [JsonPropertyName("accessTokens")]
    public required IReadOnlyList<SeededAccessToken> AccessTokens { get; init; }

    /// <summary>
    /// The keys of the provider and of each client organization, or null when the run has no provider.
    /// </summary>
    [JsonPropertyName("provider")]
    public required SeededProviderKeys? Provider { get; init; }

    /// <summary>
    /// Copies <paramref name="users"/> and <paramref name="accessTokens"/>, so later changes to the sources do not
    /// alter the result.
    /// </summary>
    internal static SeedCredentials From(
        Organization? organization,
        OrganizationApiKey? apiKey,
        string? organizationKeyB64,
        IEnumerable<SeededUserCredentials> users,
        IEnumerable<SeededAccessToken> accessTokens) =>
        new()
        {
            OrganizationApi = OrganizationApiCredentials.From(organization, apiKey),
            OrganizationKeyB64 = organizationKeyB64,
            Users = [.. users],
            AccessTokens = [.. accessTokens],
            Provider = null
        };

    internal static SeedCredentials ForProvider(
        SeededProviderKeys provider,
        IEnumerable<SeededUserCredentials> users) =>
        new()
        {
            OrganizationApi = null,
            OrganizationKeyB64 = null,
            Users = [.. users],
            AccessTokens = [],
            Provider = provider
        };
}
