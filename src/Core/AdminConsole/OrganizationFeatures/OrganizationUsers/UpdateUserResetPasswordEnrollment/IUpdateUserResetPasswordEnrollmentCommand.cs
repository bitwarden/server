using Bit.Core.KeyManagement.Models.Data;

namespace Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.UpdateUserResetPasswordEnrollment;

public interface IUpdateUserResetPasswordEnrollmentCommand
{
    /// <summary>
    /// Enrolls or withdraws an organization user from account recovery. Pass a non-null
    /// <paramref name="resetPasswordKey"/> to enroll, or null to withdraw.
    /// </summary>
    /// <param name="resetPasswordKeyContainedKeyId">
    /// The key id of the user key that <paramref name="resetPasswordKey"/> wraps. Null when the client does not send it.
    /// </param>
    /// <exception cref="ResetPasswordKeyUserKeyNotCurrentException">
    /// <paramref name="resetPasswordKeyContainedKeyId"/> is not the user's current user key id.
    /// </exception>
    Task UpdateUserResetPasswordEnrollmentAsync(Guid organizationId, Guid userId, string? resetPasswordKey,
        KeyId? resetPasswordKeyContainedKeyId, Guid? callingUserId);
}
