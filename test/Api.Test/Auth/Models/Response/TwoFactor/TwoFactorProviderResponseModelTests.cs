using Bit.Api.Auth.Models.Response.TwoFactor;
using Bit.Core.Auth.Enums;
using Bit.Core.Entities;
using Bit.Core.Settings;
using Bit.Test.Common.AutoFixture.Attributes;
using Bit.Test.Common.Fakes;
using Fido2NetLib.Objects;
using Xunit;

namespace Bit.Api.Test.Auth.Models.Response.TwoFactor;

public class TwoFactorProviderResponseModelTests
{
    // A stored WebAuthn key with the public key as {PUBLIC_KEY}, in the shape that the User entity's serializer writes.
    private const string WebAuthnKeyJson =
        "{\"Name\":\"Key\",\"Descriptor\":{\"Id\":\"AAAA\",\"Type\":0,\"Transports\":null}," +
        "\"PublicKey\":{PUBLIC_KEY},\"UserHandle\":\"AAAA\",\"SignatureCounter\":0," +
        "\"RegDate\":\"2024-01-01T00:00:00\",\"Migrated\":false," +
        "\"AaGuid\":\"00000000-0000-0000-0000-000000000000\"}";

    private static readonly GlobalSettings.WebAuthnSettings _settings = new() { WeakAlgorithms = ["RS256"] };

    [Theory]
    [BitAutoData(COSE.Algorithm.RS256, true)]
    [BitAutoData(COSE.Algorithm.ES384, false)]
    public void Ctor_WebAuthnProviderWithOneKey_WebAuthnKeysNeedReviewMatchesSettings(
        COSE.Algorithm algorithm, bool expected, User user)
    {
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: algorithm);
        user.TwoFactorProviders = ProvidersJson(KeyJson(authenticator));

        var model = CreateFromProvider(user, _settings);

        Assert.True(model.Enabled);
        Assert.Equal(expected, model.WebAuthnKeysNeedReview);
    }

    [Theory, BitAutoData]
    public void Ctor_WebAuthnProviderWithOneKeyOfListedAlgorithm_WebAuthnKeysNeedReviewTrue(User user)
    {
        using var notListed = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.ES384);
        using var listed = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.RS256);
        user.TwoFactorProviders = ProvidersJson(KeyJson(notListed), KeyJson(listed));

        Assert.True(CreateFromProvider(user, _settings).WebAuthnKeysNeedReview);
    }

    [Theory, BitAutoData]
    public void Ctor_SettingsEmpty_WebAuthnKeysNeedReviewFalse(User user)
    {
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.RS256);
        user.TwoFactorProviders = ProvidersJson(KeyJson(authenticator));

        Assert.False(CreateFromProvider(user, new GlobalSettings.WebAuthnSettings()).WebAuthnKeysNeedReview);
    }

    /// <summary>
    /// A stored key that cannot be read does not need review, and the provider still loads.
    /// </summary>
    [Theory]
    [BitAutoData("\"AAAA\"")]
    [BitAutoData("null")]
    public void Ctor_WebAuthnProviderWithUnreadablePublicKey_WebAuthnKeysNeedReviewFalse(
        string publicKeyJson, User user)
    {
        user.TwoFactorProviders = ProvidersJson(WebAuthnKeyJson.Replace("{PUBLIC_KEY}", publicKeyJson));
        var settings = new GlobalSettings.WebAuthnSettings { WeakAlgorithms = Enum.GetNames<COSE.Algorithm>() };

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
        user.TwoFactorProviders = ProvidersJson("\"not a key\"");
        var settings = new GlobalSettings.WebAuthnSettings { WeakAlgorithms = Enum.GetNames<COSE.Algorithm>() };

        Assert.False(CreateFromProvider(user, settings).WebAuthnKeysNeedReview);
    }

    [Theory, BitAutoData]
    public void Ctor_WebAuthnProviderWithoutKeys_WebAuthnKeysNeedReviewFalse(User user)
    {
        user.TwoFactorProviders = "{\"7\":{\"Enabled\":false,\"MetaData\":{}}}";

        Assert.False(CreateFromProvider(user, _settings).WebAuthnKeysNeedReview);
    }

    [Theory, BitAutoData]
    public void Ctor_OtherProvider_WebAuthnKeysNeedReviewNull(User user)
    {
        user.TwoFactorProviders = "{\"1\":{\"Enabled\":true,\"MetaData\":{\"Email\":\"user@example.com\"}}}";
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
        user.TwoFactorProviders = ProvidersJson(KeyJson(authenticator));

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

    private static string KeyJson(FakeWebAuthnAuthenticator authenticator) =>
        WebAuthnKeyJson.Replace("{PUBLIC_KEY}", $"\"{Convert.ToBase64String(authenticator.GetCosePublicKey())}\"");

    private static string ProvidersJson(params string[] keys) =>
        "{\"7\":{\"Enabled\":true,\"MetaData\":{" +
        string.Join(",", keys.Select((key, i) => $"\"Key{i + 1}\":{key}")) + "}}}";
}
