namespace Bit.Api.AdminConsole.Public.Models.Request;

public class SharedFolderUpdateRequestModel : SharedFolderBaseModel
{
    /// <summary>
    /// The associated groups that this shared folder is assigned to.
    /// </summary>
    public IEnumerable<SharedFolderAssociationWithPermissionsRequestModel>? Groups { get; set; }
}
