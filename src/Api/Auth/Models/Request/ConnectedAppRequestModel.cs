#nullable enable

using System.ComponentModel.DataAnnotations;
using Bit.Core.Auth.Enums;

namespace Bit.Api.Auth.Models.Request;

public class ConnectedAppRequestModel
{
    /// <summary>The registered partner's OAuth client id (e.g. <c>partner.acme</c>).</summary>
    [Required]
    [StringLength(200)]
    public required string PartnerClientId { get; set; }

    [Required]
    [StringLength(200)]
    public required string Name { get; set; }

    /// <summary>The kind of connected app. Defaults to agent access, the only type today.</summary>
    public ConnectedAppType Type { get; set; } = ConnectedAppType.AgentAccess;

    /// <summary>
    /// The agent-access PSK sealed under the user's key as an opaque <c>DataEnvelope</c> blob (a
    /// JSON object produced by the SDK). Server-opaque ciphertext — the plaintext PSK never reaches
    /// the server, and the server does not interpret the blob's structure.
    /// </summary>
    [Required]
    [StringLength(5000)]
    public required string Key { get; set; }
}

public class ConnectedAppUpdateRequestModel
{
    /// <summary>The user-chosen display name for the connection.</summary>
    [Required]
    [StringLength(200)]
    public required string Name { get; set; }
}
