using Bit.Api.Models.Response;
using Bit.Core.Entities;
using Bit.Core.Models.Data;

namespace Bit.Api.AdminConsole.Models.Response;

/// <summary>
/// A collection and the users and groups assigned to it, as returned by the collections access endpoint
/// (<c>GET /organizations/{orgId}/collections/access</c>) for reports: Access Intelligence today, and Member Access
/// once it moves to that endpoint.
/// Carries the collection's own fields (see <see cref="CollectionResponseModel"/>) plus its assignments. It does not
/// include the caller's own permissions on the collection.
/// </summary>
public class CollectionAccessReportResponseModel : CollectionResponseModel
{
    public CollectionAccessReportResponseModel(Collection collection, CollectionAccessDetails access)
        : base(collection, "collectionAccessReport")
    {
        ArgumentNullException.ThrowIfNull(access);

        Users = access.Users.Select(u => new SelectionReadOnlyResponseModel(u)).ToList();
        Groups = access.Groups.Select(g => new SelectionReadOnlyResponseModel(g)).ToList();
    }

    public IEnumerable<SelectionReadOnlyResponseModel> Users { get; }
    public IEnumerable<SelectionReadOnlyResponseModel> Groups { get; }
}
