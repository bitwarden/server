using Bit.Api.Auth.Models.Response.TwoFactor;
using Bit.Core.Entities;
using Bit.Core.Settings;
using Bit.Test.Common.AutoFixture.Attributes;
using Bit.Test.Common.Fakes;
using Fido2NetLib.Objects;
using Xunit;
using static Bit.Api.Test.Auth.Models.Response.TwoFactor.WebAuthnTwoFactorTestData;

namespace Bit.Api.Test.Auth.Models.Response.TwoFactor;

public class TwoFactorWebAuthnDetailsTests
{
    // Three zero bytes: a stored public key that is not a COSE_Key.
    private static readonly byte[] _unreadablePublicKey = [0, 0, 0];

    private static readonly GlobalSettings.WebAuthnSettings _settings = new() { AlgorithmsNeedingReview = ["RS256"] };

    [Fact]
    public void Ctor_NullUser_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new TwoFactorWebAuthnDetails(null!, _settings));
    }

    [Theory, BitAutoData]
    public void Ctor_NullTwoFactorProviders_DisabledFalse_KeysNull(User user)
    {
        user.TwoFactorProviders = null;

        var details = new TwoFactorWebAuthnDetails(user, _settings);

        Assert.False(details.Enabled);
        Assert.Null(details.Keys);
    }

    [Theory, BitAutoData]
    public void Ctor_ProviderWithEmptyMetaData_KeysEmpty(User user)
    {
        SetKeys(user, enabled: false);

        var details = new TwoFactorWebAuthnDetails(user, _settings);

        Assert.False(details.Enabled);
        Assert.NotNull(details.Keys);
        Assert.Empty(details.Keys);
    }

    [Theory, BitAutoData]
    public void Ctor_ProviderWithKeys_PopulatesKeysCollection(User user)
    {
        SetKeys(user, enabled: true,
            ("Key0", Key("Yubikey 5", _unreadablePublicKey)),
            ("Key1", Key("Backup", _unreadablePublicKey, migrated: true)));

        var details = new TwoFactorWebAuthnDetails(user, _settings);

        Assert.True(details.Enabled);
        Assert.NotNull(details.Keys);
        var keys = details.Keys.ToList();
        Assert.Equal(2, keys.Count);
        Assert.Contains(keys, k => k.Id == 0 && k.Name == "Yubikey 5" && !k.Migrated);
        Assert.Contains(keys, k => k.Id == 1 && k.Name == "Backup" && k.Migrated);
    }

    [Theory, BitAutoData]
    public void Ctor_ProviderDisabledButHasKeys_EnabledFalse_KeysStillPopulated(User user)
    {
        SetKeys(user, enabled: false, ("Key0", Key("OldKey", _unreadablePublicKey)));

        var details = new TwoFactorWebAuthnDetails(user, _settings);

        Assert.False(details.Enabled);
        Assert.NotNull(details.Keys);
        Assert.Single(details.Keys);
        Assert.Equal("OldKey", details.Keys.First().Name);
    }

    [Theory, BitAutoData]
    public void Ctor_KeyAlgorithmInSettings_NeedsReview(User user)
    {
        using var listed = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.RS256);
        using var notListed = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.ES384);
        SetKeys(user, enabled: true,
            ("Key1", Key("Listed", listed.GetCosePublicKey())),
            ("Key2", Key("Not listed", notListed.GetCosePublicKey())));

        var details = new TwoFactorWebAuthnDetails(user, _settings);

        var keys = details.Keys!.ToList();
        var listedKey = Assert.Single(keys, k => k.Id == 1);
        Assert.Equal(COSE.Algorithm.RS256, listedKey.Algorithm);
        Assert.True(listedKey.NeedsReview);
        var notListedKey = Assert.Single(keys, k => k.Id == 2);
        Assert.Equal(COSE.Algorithm.ES384, notListedKey.Algorithm);
        Assert.False(notListedKey.NeedsReview);
    }

    [Theory, BitAutoData]
    public void Ctor_SettingsEmpty_NoKeyNeedsReview(User user)
    {
        using var authenticator = new FakeWebAuthnAuthenticator(algorithm: COSE.Algorithm.RS256);
        SetKeys(user, enabled: true, ("Key1", Key("Key", authenticator.GetCosePublicKey())));

        var details = new TwoFactorWebAuthnDetails(user, new GlobalSettings.WebAuthnSettings());

        var key = Assert.Single(details.Keys!);
        Assert.Equal(COSE.Algorithm.RS256, key.Algorithm);
        Assert.False(key.NeedsReview);
    }

    /// <summary>
    /// A stored key whose public key is not a COSE_Key gives no algorithm and does not need review, and the key list
    /// still loads.
    /// </summary>
    [Theory, BitAutoData]
    public void Ctor_KeyWithUnreadablePublicKey_AlgorithmNullAndNoReview(User user)
    {
        SetKeys(user, enabled: true, ("Key1", Key("Key", _unreadablePublicKey)));
        var settings = new GlobalSettings.WebAuthnSettings
        {
            AlgorithmsNeedingReview = Enum.GetNames<COSE.Algorithm>(),
        };

        var details = new TwoFactorWebAuthnDetails(user, settings);

        var keyModel = Assert.Single(details.Keys!);
        Assert.Null(keyModel.Algorithm);
        Assert.False(keyModel.NeedsReview);
    }

    [Theory, BitAutoData]
    public void Ctor_KeyWithoutPublicKey_AlgorithmNull(User user)
    {
        SetKeys(user, enabled: true, ("Key1", Key("Key", publicKey: null)));

        var details = new TwoFactorWebAuthnDetails(user, _settings);

        var keyModel = Assert.Single(details.Keys!);
        Assert.Null(keyModel.Algorithm);
        Assert.False(keyModel.NeedsReview);
    }

    /// <summary>
    /// A key that was converted from a FIDO U2F key gives ES256, both in the record that the conversion wrote and
    /// after a 2FA login saved the key again.
    /// </summary>
    [Theory]
    [BitAutoData(false)]
    [BitAutoData(true)]
    public void Ctor_MigratedU2fKey_AlgorithmES256(bool savedAgain, User user)
    {
        using var authenticator = new FakeWebAuthnAuthenticator(FakeWebAuthnAuthenticator.GetLegacyU2fKeyHandle());
        user.TwoFactorProviders = savedAgain
            ? authenticator.GetResavedMigratedU2fTwoFactorProvidersJson("Key", 1)
            : authenticator.GetMigratedU2fTwoFactorProvidersJson("Key", 1);

        var details = new TwoFactorWebAuthnDetails(user, _settings);

        var key = Assert.Single(details.Keys!);
        Assert.True(key.Migrated);
        Assert.Equal(COSE.Algorithm.ES256, key.Algorithm);
    }
}
