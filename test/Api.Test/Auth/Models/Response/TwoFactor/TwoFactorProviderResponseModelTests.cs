using Bit.Api.Auth.Models.Response.TwoFactor;
using Bit.Core.Auth.Enums;
using Bit.Core.Entities;
using Bit.Core.Settings;
using Bit.Test.Common.AutoFixture.Attributes;
using Bit.Test.Common.Fakes;
using Fido2NetLib.Objects;
using Xunit;
using static Bit.Api.Test.Auth.Models.Response.TwoFactor.WebAuthnTwoFactorTestData;

namespace Bit.Api.Test.Auth.Models.Response.TwoFactor;

public class TwoFactorProviderResponseModelTests
{
    private static readonly GlobalSettings.WebAuthnSettings _settings = new() { AlgorithmsNeedingReview = ["RS256"] };

    [Theory]
    [BitAutoData(COSE.Algorithm.RS256, true)]
    [BitAutoData(COSE.Algorithm.ES384, false)]
    public void Ctor_WebAuthnProviderWithOneKey_WebAuthnKeysNeedReviewMatchesSettings(
        COSE.Algorithm algorithm, bool expected, User user)
    {
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: algorithm);
        SetKeys(user, enabled: true, ("Key1", Key("Key", authenticator.GetCosePublicKey())));

        var model = CreateFromProvider(user, _settings);

        Assert.True(model.Enabled);
        Assert.Equal(expected, model.WebAuthnKeysNeedReview);
    }

    [Theory, BitAutoData]
    public void Ctor_WebAuthnProviderWithOneKeyOfListedAlgorithm_WebAuthnKeysNeedReviewTrue(User user)
    {
        using var notListed = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.ES384);
        using var listed = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.RS256);
        SetKeys(user, enabled: true,
            ("Key1", Key("Not listed", notListed.GetCosePublicKey())),
            ("Key2", Key("Listed", listed.GetCosePublicKey())));

        Assert.True(CreateFromProvider(user, _settings).WebAuthnKeysNeedReview);
    }

    [Theory, BitAutoData]
    public void Ctor_SettingsEmpty_WebAuthnKeysNeedReviewFalse(User user)
    {
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.RS256);
        SetKeys(user, enabled: true, ("Key1", Key("Key", authenticator.GetCosePublicKey())));

        Assert.False(CreateFromProvider(user, new GlobalSettings.WebAuthnSettings()).WebAuthnKeysNeedReview);
    }

    /// <summary>
    /// A stored key that cannot be read does not need review, and the provider still loads.
    /// </summary>
    [Theory]
    [BitAutoData(true)]
    [BitAutoData(false)]
    public void Ctor_WebAuthnProviderWithUnreadablePublicKey_WebAuthnKeysNeedReviewFalse(
        bool publicKeyStored, User user)
    {
        // Three zero bytes are not a COSE_Key.
        SetKeys(user, enabled: true, ("Key1", Key("Key", publicKeyStored ? [0, 0, 0] : null)));
        var settings = new GlobalSettings.WebAuthnSettings
        {
            AlgorithmsNeedingReview = Enum.GetNames<COSE.Algorithm>(),
        };

        var model = CreateFromProvider(user, settings);

        Assert.True(model.Enabled);
        Assert.False(model.WebAuthnKeysNeedReview);
    }

    /// <summary>
    /// A stored key that is not a WebAuthn key object does not need review, and the provider still loads.
    /// </summary>
    [Theory, BitAutoData]
    public void Ctor_WebAuthnProviderWithMalformedKey_WebAuthnKeysNeedReviewFalse(User user)
    {
        // The serializer cannot write this shape, so the test writes the stored JSON directly.
        user.TwoFactorProviders = """{"7":{"Enabled":true,"MetaData":{"Key1":"not a key"}}}""";
        var settings = new GlobalSettings.WebAuthnSettings
        {
            AlgorithmsNeedingReview = Enum.GetNames<COSE.Algorithm>(),
        };

        Assert.False(CreateFromProvider(user, settings).WebAuthnKeysNeedReview);
    }

    [Theory, BitAutoData]
    public void Ctor_WebAuthnProviderWithoutKeys_WebAuthnKeysNeedReviewFalse(User user)
    {
        SetKeys(user, enabled: false);

        Assert.False(CreateFromProvider(user, _settings).WebAuthnKeysNeedReview);
    }

    [Theory, BitAutoData]
    public void Ctor_OtherProvider_WebAuthnKeysNeedReviewNull(User user)
    {
        user.TwoFactorProviders = """{"1":{"Enabled":true,"MetaData":{"Email":"user@example.com"}}}""";
        var provider = user.GetTwoFactorProvider(TwoFactorProviderType.Email)!;

        var model = new TwoFactorProviderResponseModel(TwoFactorProviderType.Email, provider, _settings);

        Assert.Null(model.WebAuthnKeysNeedReview);
    }

    [Theory]
    [BitAutoData(COSE.Algorithm.RS256, true)]
    [BitAutoData(COSE.Algorithm.ES384, false)]
    public void Ctor_User_WebAuthnKeysNeedReviewMatchesSettings(COSE.Algorithm algorithm, bool expected, User user)
    {
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: algorithm);
        SetKeys(user, enabled: true, ("Key1", Key("Key", authenticator.GetCosePublicKey())));

        var model = new TwoFactorProviderResponseModel(TwoFactorProviderType.WebAuthn, user, _settings);

        Assert.Equal(expected, model.WebAuthnKeysNeedReview);
    }

    [Theory, BitAutoData]
    public void Ctor_UserWithoutWebAuthnProvider_WebAuthnKeysNeedReviewFalse(User user)
    {
        user.TwoFactorProviders = null;

        var model = new TwoFactorProviderResponseModel(TwoFactorProviderType.WebAuthn, user, _settings);

        Assert.False(model.Enabled);
        Assert.False(model.WebAuthnKeysNeedReview);
    }

    private static TwoFactorProviderResponseModel CreateFromProvider(User user,
        GlobalSettings.WebAuthnSettings settings) =>
        new(TwoFactorProviderType.WebAuthn, user.GetTwoFactorProvider(TwoFactorProviderType.WebAuthn)!, settings);
}
