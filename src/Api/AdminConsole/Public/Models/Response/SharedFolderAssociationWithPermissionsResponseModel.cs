using System.Text.Json.Serialization;
using Bit.Core.Models.Data;

namespace Bit.Api.AdminConsole.Public.Models.Response;

public class SharedFolderAssociationWithPermissionsResponseModel : SharedFolderAssociationWithPermissionsBaseModel
{
    [JsonConstructor]
    public SharedFolderAssociationWithPermissionsResponseModel()
    {
    }

    public SharedFolderAssociationWithPermissionsResponseModel(CollectionAccessSelection selection)
    {
        ArgumentNullException.ThrowIfNull(selection);

        Id = selection.Id;
        ReadOnly = selection.ReadOnly;
        HidePasswords = selection.HidePasswords;
        Manage = selection.Manage;
    }
}
