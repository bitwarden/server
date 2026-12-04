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
    /// The client-generated agent-access data payload, sealed under the user's key as an opaque
    /// <c>DataEnvelope</c> (the PSK at pairing, the transport state later). Server-opaque ciphertext —
    /// the plaintext never reaches the server, and the server does not interpret the blob's structure.
    /// </summary>
    [Required]
    [StringLength(10000)]
    public required string Data { get; set; }
}

public class ConnectedAppUpdateRequestModel
{
    /// <summary>The user-chosen display name for the connection. Omit to leave the name unchanged.</summary>
    [StringLength(200)]
    public string? Name { get; set; }

    /// <summary>
    /// The re-sealed agent-access data payload (e.g. transport state a client has initialized), to
    /// sync to the user's other clients. Opaque to the server. Omit to leave the stored data unchanged.
    /// </summary>
    [StringLength(10000)]
    public string? Data { get; set; }
}
