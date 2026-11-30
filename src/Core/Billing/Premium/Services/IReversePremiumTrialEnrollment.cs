using Bit.Core.Auth.Enums;
using Bit.Core.Billing.Enums;
using Bit.Core.Entities;

namespace Bit.Core.Billing.Premium.Services;

/// <summary>
/// Decides, once, whether a new account gets the reverse Premium trial.
/// </summary>
public interface IReversePremiumTrialEnrollment
{
    /// <summary>
    /// Records the reverse Premium trial outcome on a user that has not been saved yet: ineligible,
    /// control, or trial with an end date. Call it before the user is created so the outcome is
    /// stored by the same write. It performs no I/O.
    /// </summary>
    /// <remarks>
    /// Does nothing when the reverse Premium trial is turned off or the instance is self-hosted, which
    /// leaves the account not evaluated. Eligibility is an allow-list: a path that is not explicitly
    /// eligible is ineligible.
    /// </remarks>
    /// <param name="user">The new, unsaved user. <see cref="User.EmailVerified"/> must already be set.</param>
    /// <param name="registrationPath">How the account is being registered.</param>
    /// <param name="registrationSource">
    /// For <see cref="RegistrationPath.EmailVerification"/>, the source recorded on the validated
    /// registration token. Null means unknown, which is ineligible.
    /// </param>
    void Assign(User user, RegistrationPath registrationPath, RegistrationSource? registrationSource = null);
}
