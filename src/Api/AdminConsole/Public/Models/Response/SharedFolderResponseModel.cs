using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Bit.Api.Models.Public.Response;
using Bit.Core.Entities;
using Bit.Core.Models.Data;

namespace Bit.Api.AdminConsole.Public.Models.Response;

/// <summary>
/// A shared folder.
/// </summary>
public class SharedFolderResponseModel : SharedFolderBaseModel, IResponseModel
{
    [JsonConstructor]
    public SharedFolderResponseModel()
    {
    }

    public SharedFolderResponseModel(Collection collection, IEnumerable<CollectionAccessSelection>? groups)
    {
        ArgumentNullException.ThrowIfNull(collection);

        Id = collection.Id;
        ExternalId = collection.ExternalId;
        Groups = groups?.Select(c => new SharedFolderAssociationWithPermissionsResponseModel(c));
    }

    /// <summary>
    /// String representing the object's type. Objects of the same type share the same properties.
    /// </summary>
    /// <example>sharedFolder</example>
    [Required]
    public string Object => "sharedFolder";
    /// <summary>
    /// The shared folder's unique identifier.
    /// </summary>
    /// <example>539a36c5-e0d2-4cf9-979e-51ecf5cf6593</example>
    [Required]
    public Guid Id { get; set; }
    /// <summary>
    /// The associated groups that this shared folder is assigned to.
    /// </summary>
    public IEnumerable<SharedFolderAssociationWithPermissionsResponseModel>? Groups { get; set; }
}
