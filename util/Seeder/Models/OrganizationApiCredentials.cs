using System.Text.Json.Serialization;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.Entities;

namespace Bit.Seeder.Models;

/// <summary>
/// The API key credentials of a seeded organization.
/// Property names are fixed, so every serializer configuration writes the same JSON.
/// </summary>
public record OrganizationApiCredentials
{
    /// <summary>
    /// The client ID in the form <c>organization.{organizationId}</c>.
    /// </summary>
    [JsonPropertyName("clientId")]
    public required string ClientId { get; init; }

    /// <summary>
    /// The organization API key.
    /// </summary>
    [JsonPropertyName("clientSecret")]
    public required string ClientSecret { get; init; }

    /// <summary>
    /// Returns null when there is no organization, the organization has no API access, or no key was created.
    /// </summary>
    internal static OrganizationApiCredentials? From(Organization? organization, OrganizationApiKey? apiKey)
    {
        if (organization is not { UseApi: true } || apiKey is null)
        {
            return null;
        }

        return new OrganizationApiCredentials
        {
            ClientId = $"organization.{organization.Id}",
            ClientSecret = apiKey.ApiKey
        };
    }
}
