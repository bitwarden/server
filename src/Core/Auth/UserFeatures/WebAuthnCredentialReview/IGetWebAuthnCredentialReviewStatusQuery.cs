using Bit.Core.Entities;
using Bit.Core.Settings;

namespace Bit.Core.Auth.UserFeatures.WebAuthnCredentialReview;

public interface IGetWebAuthnCredentialReviewStatusQuery
{
    /// <summary>
    /// Returns whether the user has login passkeys or 2FA passkeys whose algorithm is in
    /// <see cref="GlobalSettings.WebAuthnSettings.AlgorithmsNeedingReview"/>. Informative only: the passkeys still
    /// work for login. Login passkeys never need review when the Require SSO policy blocks passkey login for the
    /// user, because the user can neither use nor replace them.
    /// </summary>
    Task<WebAuthnCredentialReviewStatus> GetReviewStatusAsync(User user);
}
