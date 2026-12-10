using Bit.Core.Auth.UserFeatures.WebAuthnCredentialReview;
using Bit.Core.Models.Api;
using Bit.Core.Settings;

namespace Bit.Api.Auth.Models.Response.WebAuthn;

/// <summary>
/// Whether the user has login passkeys or 2FA passkeys whose algorithm is in
/// <see cref="GlobalSettings.WebAuthnSettings.AlgorithmsNeedingReview"/>. Informative only: the passkeys still work
/// for login.
/// </summary>
public class WebAuthnCredentialReviewStatusResponseModel : ResponseModel
{
    private const string ResponseObj = "webauthnCredentialReviewStatus";

    public WebAuthnCredentialReviewStatusResponseModel(WebAuthnCredentialReviewStatus status)
        : base(ResponseObj)
    {
        LoginCredentialsNeedReview = status.LoginCredentialsNeedReview;
        TwoFactorCredentialsNeedReview = status.TwoFactorCredentialsNeedReview;
    }

    /// <summary>
    /// Whether one or more of the user's login passkeys need review. Always <c>false</c> when the Require SSO policy
    /// blocks passkey login for the user.
    /// </summary>
    public bool LoginCredentialsNeedReview { get; set; }

    /// <summary>
    /// Whether one or more of the user's 2FA passkeys need review.
    /// </summary>
    public bool TwoFactorCredentialsNeedReview { get; set; }
}
