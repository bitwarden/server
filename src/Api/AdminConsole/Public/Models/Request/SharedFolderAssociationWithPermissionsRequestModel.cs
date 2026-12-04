using Bit.Core.Models.Data;

namespace Bit.Api.AdminConsole.Public.Models.Request;

public class SharedFolderAssociationWithPermissionsRequestModel : SharedFolderAssociationWithPermissionsBaseModel
{
    public CollectionAccessSelection ToCollectionAccessSelection() => new()
    {
        Id = Id!.Value,
        ReadOnly = ReadOnly!.Value,
        HidePasswords = HidePasswords.GetValueOrDefault(),
        Manage = Manage.GetValueOrDefault()
    };
}
