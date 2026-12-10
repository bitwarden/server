using System.ComponentModel.DataAnnotations;
using Bit.Core.Utilities;

namespace Bit.Api.AdminConsole.Models.Request.Organizations;

public class AcceptOrganizationInviteLinkRequestModel
{
    [Required]
    public required Guid OrganizationId { get; set; }

    [Required]
    public required Guid Code { get; set; }

    [UnsignedSharedKey]
    [EncryptedStringLength(10000)]
    public string? ResetPasswordKey { get; set; }

    /// <summary>
    /// The key id of the user key that <see cref="ResetPasswordKey"/> wraps.
    /// </summary>
    [KeyId]
    public string? ResetPasswordKeyContainedKeyId { get; set; }
}
