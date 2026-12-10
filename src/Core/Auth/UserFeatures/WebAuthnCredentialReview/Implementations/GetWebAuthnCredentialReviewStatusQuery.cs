using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Repositories;
using Bit.Core.Auth.Utilities;
using Bit.Core.Entities;
using Bit.Core.Settings;

namespace Bit.Core.Auth.UserFeatures.WebAuthnCredentialReview.Implementations;

public class GetWebAuthnCredentialReviewStatusQuery : IGetWebAuthnCredentialReviewStatusQuery
{
    private readonly IWebAuthnCredentialRepository _webAuthnCredentialRepository;
    private readonly IGlobalSettings _globalSettings;

    public GetWebAuthnCredentialReviewStatusQuery(
        IWebAuthnCredentialRepository webAuthnCredentialRepository,
        IGlobalSettings globalSettings)
    {
        _webAuthnCredentialRepository = webAuthnCredentialRepository;
        _globalSettings = globalSettings;
    }

    public async Task<WebAuthnCredentialReviewStatus> GetReviewStatusAsync(User user)
    {
        var settings = _globalSettings.WebAuthn;
        if (settings.CoseAlgorithmsNeedingReview.Count == 0)
        {
            return new WebAuthnCredentialReviewStatus(
                LoginCredentialsNeedReview: false,
                TwoFactorCredentialsNeedReview: false);
        }

        var loginCredentials = await _webAuthnCredentialRepository.GetManyByUserIdAsync(user.Id);
        var loginCredentialsNeedReview = loginCredentials.Any(c =>
            WebAuthnCredentialAlgorithms.NeedsReview(WebAuthnCredentialAlgorithms.GetAlgorithm(c.PublicKey), settings));

        var twoFactorCredentialsNeedReview = WebAuthnCredentialAlgorithms.AnyTwoFactorKeyNeedsReview(
            user.GetTwoFactorProvider(TwoFactorProviderType.WebAuthn), settings);

        return new WebAuthnCredentialReviewStatus(loginCredentialsNeedReview, twoFactorCredentialsNeedReview);
    }
}
