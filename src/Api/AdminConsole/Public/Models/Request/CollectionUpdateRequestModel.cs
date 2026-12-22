// FIXME: Update this file to be null safe and then delete the line below
#nullable disable

namespace Bit.Api.AdminConsole.Public.Models.Request;

public class CollectionUpdateRequestModel : CollectionBaseModel
{
    /// <summary>
    /// The associated groups that this collection is assigned to.
    /// </summary>
    public IEnumerable<AssociationWithPermissionsRequestModel> Groups { get; set; }
}
