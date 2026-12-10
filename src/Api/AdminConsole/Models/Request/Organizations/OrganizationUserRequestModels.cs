// FIXME: Update this file to be null safe and then delete the line below
#nullable disable

using System.ComponentModel.DataAnnotations;
using Bit.Api.Models.Request;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Models.Data;
using Bit.Core.Models.Data.Organizations.OrganizationUsers;
using Bit.Core.Utilities;

namespace Bit.Api.AdminConsole.Models.Request.Organizations;

public class OrganizationUserInviteRequestModel
{
    [Required]
    [StrictEmailAddressList]
    public IEnumerable<string> Emails { get; set; }
    [Required]
    [EnumDataType(typeof(OrganizationUserType))]
    public OrganizationUserType? Type { get; set; }
    public bool AccessSecretsManager { get; set; }
    public Permissions Permissions { get; set; }
    public IEnumerable<SelectionReadOnlyRequestModel> Collections { get; set; }
    public IEnumerable<Guid> Groups { get; set; }

    public OrganizationUserInviteData ToData()
    {
        return new OrganizationUserInviteData
        {
            Emails = Emails,
            Type = Type,
            AccessSecretsManager = AccessSecretsManager,
            Collections = Collections?.Select(c => c.ToSelectionReadOnly()),
            Groups = Groups,
            Permissions = Permissions,
        };
    }
}

public class OrganizationUserAcceptInitRequestModel
{
    [Required]
    public string Token { get; set; }
    [Required]
    public string Key { get; set; }
    [Required]
    public OrganizationKeysRequestModel Keys { get; set; }
    [EncryptedString]
    [EncryptedStringLength(1000)]
    public string CollectionName { get; set; }
}

public class OrganizationUserAcceptRequestModel
{
    [Required]
    public string Token { get; set; }
    // Used to auto-enroll in master password reset
    [UnsignedSharedKey]
    [EncryptedStringLength(10000)]
    public string ResetPasswordKey { get; set; }
    /// <summary>
    /// The key id of the user key that <see cref="ResetPasswordKey"/> wraps.
    /// </summary>
    [KeyId]
    public string ResetPasswordKeyContainedKeyId { get; set; }
}

public class OrganizationUserConfirmRequestModel
{
    [Required]
    public string Key { get; set; }

    [EncryptedString]
    [EncryptedStringLength(1000)]
    public string DefaultUserCollectionName { get; set; }
}

public class OrganizationUserBulkConfirmRequestModelEntry
{
    [Required]
    public Guid Id { get; set; }
    [Required]
    public string Key { get; set; }
}

public class OrganizationUserBulkConfirmRequestModel
{
    [Required]
    public IEnumerable<OrganizationUserBulkConfirmRequestModelEntry> Keys { get; set; }

    [EncryptedString]
    [EncryptedStringLength(1000)]
    public string DefaultUserCollectionName { get; set; }

    public Dictionary<Guid, string> ToDictionary()
    {
        return Keys.ToDictionary(e => e.Id, e => e.Key);
    }
}

public class OrganizationUserUpdateRequestModel
{
    [Required]
    [EnumDataType(typeof(OrganizationUserType))]
    public OrganizationUserType? Type { get; set; }
    public bool AccessSecretsManager { get; set; }
    public bool AccessPam { get; set; }
    public Permissions Permissions { get; set; }
    public IEnumerable<SelectionReadOnlyRequestModel> Collections { get; set; }
    public IEnumerable<Guid> Groups { get; set; }

#nullable enable
    [StrictEmailAddressNullable]
    [StringLength(256)]
    public string? Email { get; set; }

    [StringLength(50)]
    public string? Name { get; set; }

    public string? DefaultUserCollectionName { get; set; }
#nullable disable

    public OrganizationUser ToOrganizationUser(OrganizationUser existingUser)
    {
        existingUser.Type = Type.Value;
        // Custom permissions only apply to the Custom role. Clear them for any other role so a member demoted from
        // Custom doesn't keep a stale permissions blob.
        existingUser.Permissions = Type.Value == OrganizationUserType.Custom
            ? CoreHelpers.ClassToJsonData(Permissions)
            : null;
        existingUser.AccessSecretsManager = AccessSecretsManager;
        existingUser.AccessPam = AccessPam;
        return existingUser;
    }
}

public class OrganizationUserResetPasswordEnrollmentRequestModel
{
    [EncryptedStringLength(10000)]
    public string ResetPasswordKey { get; set; }
    /// <summary>
    /// The key id of the user key that <see cref="ResetPasswordKey"/> wraps.
    /// </summary>
    [KeyId]
    public string ResetPasswordKeyContainedKeyId { get; set; }
    public string MasterPasswordHash { get; set; }
}
#nullable enable
public class OrganizationUserBulkRequestModel
{
    [Required, MinLength(1)]
    public IEnumerable<Guid> Ids { get; set; } = new List<Guid>();

    [EncryptedString]
    [EncryptedStringLength(1000)]
    public string? DefaultUserCollectionName { get; set; }
}
#nullable disable
