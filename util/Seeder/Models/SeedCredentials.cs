using System.Text.Json.Serialization;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.Entities;

namespace Bit.Seeder.Models;

public record SeedCredentials
{
    /// <summary>
    /// The organization API key credentials, or null when the run has no organization or the organization has no API access.
    /// </summary>
    [JsonPropertyName("organizationApi")]
    public required OrganizationApiCredentials? OrganizationApi { get; init; }

    /// <summary>
    /// The decrypted organization key, base64 encoded, or null when the run has no organization.
    /// </summary>
    [JsonPropertyName("organizationKeyB64")]
    public required string? OrganizationKeyB64 { get; init; }

    [JsonPropertyName("users")]
    public required IReadOnlyList<SeededUserCredentials> Users { get; init; }

    /// <summary>
    /// Copies <paramref name="users"/>, so later changes to the source do not alter the result.
    /// </summary>
    internal static SeedCredentials From(
        Organization? organization,
        OrganizationApiKey? apiKey,
        string? organizationKeyB64,
        IEnumerable<SeededUserCredentials> users) =>
        new()
        {
            OrganizationApi = OrganizationApiCredentials.From(organization, apiKey),
            OrganizationKeyB64 = organizationKeyB64,
            Users = [.. users]
        };
}
