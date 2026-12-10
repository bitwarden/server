using Bit.Core.Exceptions;

namespace Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.UpdateUserResetPasswordEnrollment;

/// <summary>
/// The account recovery key contains a user key other than the user's current user key.
/// </summary>
public class ResetPasswordKeyUserKeyNotCurrentException()
    : UnprocessableEntityException("The account recovery key does not contain the current user key.");
