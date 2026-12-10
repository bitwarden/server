namespace Bit.Core.Auth.UserFeatures.WebAuthnCredentialReview;

/// <summary>
/// Whether a user has login passkeys or 2FA passkeys that the user should review.
/// </summary>
/// <param name="LoginCredentialsNeedReview">One or more of the user's login passkeys need review.</param>
/// <param name="TwoFactorCredentialsNeedReview">One or more of the user's 2FA passkeys need review.</param>
public record WebAuthnCredentialReviewStatus(bool LoginCredentialsNeedReview, bool TwoFactorCredentialsNeedReview);
