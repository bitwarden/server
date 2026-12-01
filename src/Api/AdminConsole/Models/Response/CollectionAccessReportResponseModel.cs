using Bit.Api.Models.Response;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Models.Api;
using Bit.Core.Models.Data;

namespace Bit.Api.AdminConsole.Models.Response;

/// <summary>
/// A collection and the users and groups assigned to it, as returned by the collections access endpoint
/// (<c>GET /organizations/{orgId}/collections/access</c>) for reports.
/// Carries only the fields the reports read: Access Intelligence today, and Member Access once it moves to that
/// endpoint. It does not include the caller's own permissions on the collection.
/// </summary>
public class CollectionAccessReportResponseModel : ResponseModel
{
    public CollectionAccessReportResponseModel(Collection collection, CollectionAccessDetails access)
        : base("collectionAccessReport")
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(access);

        Id = collection.Id;
        Name = collection.Name;
        Type = collection.Type;
        DefaultUserCollectionEmail = collection.DefaultUserCollectionEmail;
        Users = access.Users.Select(u => new SelectionReadOnlyResponseModel(u)).ToList();
        Groups = access.Groups.Select(g => new SelectionReadOnlyResponseModel(g)).ToList();
    }

    public Guid Id { get; }

    /// <summary>
    /// The encrypted collection name.
    /// </summary>
    public string Name { get; }

    public CollectionType Type { get; }

    /// <summary>
    /// The email of the member who owns a My Items collection. Null for shared collections.
    /// </summary>
    public string? DefaultUserCollectionEmail { get; }

    public IEnumerable<SelectionReadOnlyResponseModel> Users { get; }
    public IEnumerable<SelectionReadOnlyResponseModel> Groups { get; }
}
