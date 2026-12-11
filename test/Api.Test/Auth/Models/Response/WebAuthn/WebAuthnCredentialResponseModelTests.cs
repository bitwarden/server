using Bit.Api.Auth.Models.Response.WebAuthn;
using Bit.Core.Auth.Entities;
using Bit.Core.Settings;
using Bit.Core.Utilities;
using Bit.Test.Common.AutoFixture.Attributes;
using Bit.Test.Common.Fakes;
using Fido2NetLib.Objects;
using Xunit;

namespace Bit.Api.Test.Auth.Models.Response.WebAuthn;

public class WebAuthnCredentialResponseModelTests
{
    private static readonly GlobalSettings.WebAuthnSettings _settings = new() { AlgorithmsNeedingReview = ["RS256"] };

    [Theory]
    [BitAutoData(COSE.Algorithm.RS256, true)]
    [BitAutoData(COSE.Algorithm.ES384, false)]
    public void Ctor_Credential_AlgorithmAndNeedsReview(COSE.Algorithm algorithm, bool expectedNeedsReview,
        WebAuthnCredential credential)
    {
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: algorithm);
        credential.PublicKey = CoreHelpers.Base64UrlEncode(authenticator.GetCosePublicKey());

        var model = new WebAuthnCredentialResponseModel(credential, _settings);

        Assert.Equal(algorithm, model.Algorithm);
        Assert.Equal(expectedNeedsReview, model.NeedsReview);
    }

    [Theory, BitAutoData]
    public void Ctor_SettingsEmpty_NeedsReviewFalse(WebAuthnCredential credential)
    {
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.RS256);
        credential.PublicKey = CoreHelpers.Base64UrlEncode(authenticator.GetCosePublicKey());

        var model = new WebAuthnCredentialResponseModel(credential, new GlobalSettings.WebAuthnSettings());

        Assert.Equal(COSE.Algorithm.RS256, model.Algorithm);
        Assert.False(model.NeedsReview);
    }

    /// <summary>
    /// A stored public key that cannot be read gives no algorithm and does not need review.
    /// </summary>
    [Theory]
    [BitAutoData("AAAA")]
    [BitAutoData("A")]
    [BitAutoData("")]
    public void Ctor_UnreadablePublicKey_AlgorithmNullAndNoReview(string publicKey, WebAuthnCredential credential)
    {
        credential.PublicKey = publicKey;
        var settings = new GlobalSettings.WebAuthnSettings
        {
            AlgorithmsNeedingReview = Enum.GetNames<COSE.Algorithm>(),
        };

        var model = new WebAuthnCredentialResponseModel(credential, settings);

        Assert.Null(model.Algorithm);
        Assert.False(model.NeedsReview);
    }
}
