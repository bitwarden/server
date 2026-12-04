#nullable enable

using System.ComponentModel.DataAnnotations;
using Bit.Core.Auth.Entities;

namespace Bit.Api.Auth.Models.Request;

/// <summary>
/// A connected-app rotation item: the connection's id plus its data re-wrapped under the new user key.
/// Used by the account key-rotation flow to re-wrap every agent connection under the new user key.
/// </summary>
public class ConnectedAppWithIdRequestModel : ConnectedAppRequestModel
{
    [Required]
    public Guid? Id { get; set; }

    /// <summary>
    /// Applies the re-wrapped <see cref="ConnectedAppRequestModel.Data"/> to an existing connection. Only
    /// the sealed payload changes during rotation; the command stamps the revision date.
    /// </summary>
    public ConnectedApp UpdateConnectedApp(ConnectedApp existing)
    {
        existing.Data = Data;
        return existing;
    }
}
