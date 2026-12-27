using System.Text.Json.Serialization;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Seeder.Sdk;

namespace Bit.Seeder.Models;

/// <summary>
/// The login credentials and decrypted user key of one seeded user.
/// Property names are fixed, so every serializer configuration writes the same JSON.
/// </summary>
public record SeededUserCredentials
{
    /// <summary>
    /// The account email after mangling. Trimmed and in lower case, it is the salt of <see cref="MasterPasswordHash"/>.
    /// </summary>
    [JsonPropertyName("email")]
    public required string Email { get; init; }

    /// <summary>
    /// The client-side hash derived from the master password, <see cref="Email"/> and <see cref="KdfIterations"/>.
    /// </summary>
    [JsonPropertyName("masterPasswordHash")]
    public required string MasterPasswordHash { get; init; }

    /// <summary>
    /// The decrypted user key, base64 encoded. It decrypts the account's Vault Data.
    /// </summary>
    [JsonPropertyName("userKeyB64")]
    public required string UserKeyB64 { get; init; }

    /// <summary>
    /// The PBKDF2-SHA256 iteration count the account was seeded with.
    /// </summary>
    [JsonPropertyName("kdfIterations")]
    public required int KdfIterations { get; init; }

    /// <summary>
    /// The member's status in the organization, written as the enum member name, or null for an individual user.
    /// </summary>
    [JsonPropertyName("status")]
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public required OrganizationUserStatusType? Status { get; init; }

    internal static SeededUserCredentials ForOrganizationMember(
        User user,
        OrganizationUser organizationUser,
        V1MasterPasswordRegistrationResponse keys) =>
        new()
        {
            Email = user.Email,
            MasterPasswordHash = keys.MasterPasswordAuthentication.MasterPasswordAuthenticationHash,
            UserKeyB64 = keys.UserKey,
            KdfIterations = user.KdfIterations,
            Status = organizationUser.Status
        };

    internal static SeededUserCredentials ForIndividual(User user, V1MasterPasswordRegistrationResponse keys) =>
        new()
        {
            Email = user.Email,
            MasterPasswordHash = keys.MasterPasswordAuthentication.MasterPasswordAuthenticationHash,
            UserKeyB64 = keys.UserKey,
            KdfIterations = user.KdfIterations,
            Status = null
        };
}
