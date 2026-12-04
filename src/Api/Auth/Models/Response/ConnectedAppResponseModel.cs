#nullable enable

using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Enums;
using Bit.Core.Models.Api;

namespace Bit.Api.Auth.Models.Response;

public class ConnectedAppResponseModel : ResponseModel
{
    public ConnectedAppResponseModel(ConnectedApp connection, string obj = "connectedApp")
        : base(obj)
    {
        ArgumentNullException.ThrowIfNull(connection);

        Id = connection.Id;
        Type = connection.Type;
        PartnerClientId = connection.PartnerClientId;
        Name = connection.Name;
        Data = connection.Data;
        CreationDate = connection.CreationDate;
        RevisionDate = connection.RevisionDate;
        RevokedDate = connection.RevokedDate;
    }

    public Guid Id { get; set; }
    public ConnectedAppType Type { get; set; }
    public string PartnerClientId { get; set; }
    public string Name { get; set; }

    /// <summary>The user-key-sealed agent-access payload, returned for clients to decrypt locally.</summary>
    public string Data { get; set; }
    public DateTime CreationDate { get; set; }
    public DateTime RevisionDate { get; set; }
    public DateTime? RevokedDate { get; set; }
}
