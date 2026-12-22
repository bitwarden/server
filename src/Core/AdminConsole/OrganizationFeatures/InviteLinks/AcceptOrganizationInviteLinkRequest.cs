using Bit.Core.Entities;
using Bit.Core.KeyManagement.Models.Data;

namespace Bit.Core.AdminConsole.OrganizationFeatures.InviteLinks;

public record AcceptOrganizationInviteLinkRequest
{
    public required Guid OrganizationId { get; init; }
    public required Guid Code { get; init; }
    public required User User { get; init; }
    public string? ResetPasswordKey { get; init; }
    public KeyId? ResetPasswordKeyContainedKeyId { get; init; }
}
