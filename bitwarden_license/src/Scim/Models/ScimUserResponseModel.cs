using Bit.Core.Models.Data.Organizations.OrganizationUsers;
using Bit.Scim.Utilities;

namespace Bit.Scim.Models;

public class ScimUserResponseModel : BaseScimUserModel
{
    public ScimUserResponseModel()
        : base(true)
    {
        Meta = new ScimMetaModel("User");
        Groups = new List<UserGroupReference>();
    }

    public ScimUserResponseModel(OrganizationUserUserDetails orgUser)
        : this()
    {
        Id = orgUser.Id;
        ExternalId = orgUser.ExternalId;
        UserName = orgUser.ScimUserName();
        DisplayName = orgUser.Name;
        Emails = new List<EmailModel> { new EmailModel(orgUser.Email) };
        Name = new NameModel(orgUser.Name);
        Active = orgUser.Status != Core.Enums.OrganizationUserStatusType.Revoked;
    }

    public Guid Id { get; set; }
    public ScimMetaModel Meta { get; private set; }
}
