using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using Bit.Api.Models.Response;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Models.Data;
using Bit.HttpExtensions;

namespace Bit.Api.AdminConsole.Models.Response;

/// <summary>
/// A collection and the users and groups assigned to it.
/// It does not include the caller's own permissions on the collection.
/// </summary>
public class CollectionAssignmentsResponseModel : ResponseModel
{
    [SetsRequiredMembers]
    public CollectionAssignmentsResponseModel(Collection collection, CollectionAccessDetails access)
        : base("collectionAssignments")
    {
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(access);

        Id = collection.Id;
        OrganizationId = collection.OrganizationId;
        Name = collection.Name;
        ExternalId = collection.ExternalId;
        Type = collection.Type;
        DefaultUserCollectionEmail = collection.DefaultUserCollectionEmail;
        Users = access.Users.Select(u => new SelectionReadOnlyResponseModel(u));
        Groups = access.Groups.Select(g => new SelectionReadOnlyResponseModel(g));
    }

    [JsonConstructor]
    public CollectionAssignmentsResponseModel() : base("collectionAssignments")
    {
    }

    public Guid Id { get; init; }
    public Guid OrganizationId { get; init; }

    /// <summary>
    /// The encrypted collection name.
    /// </summary>
    public required string Name { get; init; }
    public string? ExternalId { get; init; }
    public CollectionType Type { get; init; }

    /// <summary>
    /// The email of the member who owns a My Items collection. Null for shared collections.
    /// </summary>
    public string? DefaultUserCollectionEmail { get; init; }

    /// <summary>
    /// The users assigned directly to the collection.
    /// </summary>
    public required IEnumerable<SelectionReadOnlyResponseModel> Users { get; init; }

    /// <summary>
    /// The groups assigned to the collection.
    /// </summary>
    public required IEnumerable<SelectionReadOnlyResponseModel> Groups { get; init; }
}
