using Bit.Api.Auth.Models.Response.TwoFactor;
using Bit.Core.Entities;
using Bit.Core.Settings;
using Bit.Test.Common.AutoFixture.Attributes;
using Bit.Test.Common.Fakes;
using Fido2NetLib.Objects;
using Xunit;

namespace Bit.Api.Test.Auth.Models.Response.TwoFactor;

public class TwoFactorWebAuthnDetailsTests
{
    // WebAuthnData properties have internal setters not accessible from Api.Test, so
    // these tests seed the provider data via raw JSON — the same shape the User entity's
    // serializer produces in production. Mirrors the integration test's EnrollUserInWebAuthn.
    private const string WebAuthnKeyJson =
        "{\"Name\":\"{NAME}\",\"Descriptor\":{\"Id\":\"AAAA\",\"Type\":0,\"Transports\":null}," +
        "\"PublicKey\":\"AAAA\",\"UserHandle\":\"AAAA\",\"SignatureCounter\":0," +
        "\"RegDate\":\"2024-01-01T00:00:00\",\"Migrated\":{MIGRATED}," +
        "\"AaGuid\":\"00000000-0000-0000-0000-000000000000\"}";

    private static readonly GlobalSettings.WebAuthnSettings _settings = new() { WeakAlgorithms = ["RS256"] };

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
        user.TwoFactorProviders = "{\"7\":{\"Enabled\":false,\"MetaData\":{}}}";

        var details = new TwoFactorWebAuthnDetails(user, _settings);

        Assert.False(details.Enabled);
        Assert.NotNull(details.Keys);
        Assert.Empty(details.Keys);
    }

    [Theory, BitAutoData]
    public void Ctor_ProviderWithKeys_PopulatesKeysCollection(User user)
    {
        var key0 = WebAuthnKeyJson.Replace("{NAME}", "Yubikey 5").Replace("{MIGRATED}", "false");
        var key1 = WebAuthnKeyJson.Replace("{NAME}", "Backup").Replace("{MIGRATED}", "true");
        user.TwoFactorProviders =
            $"{{\"7\":{{\"Enabled\":true,\"MetaData\":{{\"Key0\":{key0},\"Key1\":{key1}}}}}}}";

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
        var key0 = WebAuthnKeyJson.Replace("{NAME}", "OldKey").Replace("{MIGRATED}", "false");
        user.TwoFactorProviders =
            $"{{\"7\":{{\"Enabled\":false,\"MetaData\":{{\"Key0\":{key0}}}}}}}";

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
        user.TwoFactorProviders = $"{{\"7\":{{\"Enabled\":true,\"MetaData\":{{" +
            $"\"Key1\":{KeyJson("Listed", listed)},\"Key2\":{KeyJson("Not listed", notListed)}}}}}}}";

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
        user.TwoFactorProviders =
            $"{{\"7\":{{\"Enabled\":true,\"MetaData\":{{\"Key1\":{KeyJson("Key", authenticator)}}}}}}}";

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
        var key = WebAuthnKeyJson.Replace("{NAME}", "Key").Replace("{MIGRATED}", "false");
        user.TwoFactorProviders = $"{{\"7\":{{\"Enabled\":true,\"MetaData\":{{\"Key1\":{key}}}}}}}";
        var settings = new GlobalSettings.WebAuthnSettings { WeakAlgorithms = Enum.GetNames<COSE.Algorithm>() };

        var details = new TwoFactorWebAuthnDetails(user, settings);

        var keyModel = Assert.Single(details.Keys!);
        Assert.Null(keyModel.Algorithm);
        Assert.False(keyModel.NeedsReview);
    }

    [Theory, BitAutoData]
    public void Ctor_KeyWithoutPublicKey_AlgorithmNull(User user)
    {
        var key = WebAuthnKeyJson.Replace("{NAME}", "Key").Replace("{MIGRATED}", "false")
            .Replace("\"PublicKey\":\"AAAA\"", "\"PublicKey\":null");
        user.TwoFactorProviders = $"{{\"7\":{{\"Enabled\":true,\"MetaData\":{{\"Key1\":{key}}}}}}}";

        var details = new TwoFactorWebAuthnDetails(user, _settings);

        var keyModel = Assert.Single(details.Keys!);
        Assert.Null(keyModel.Algorithm);
        Assert.False(keyModel.NeedsReview);
    }

    /// <summary>
    /// A key that was converted from a FIDO U2F key gives ES256, both in the record that the conversion wrote and
    /// after a two-step login saved the key again.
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

    private static string KeyJson(string name, FakeWebAuthnAuthenticator authenticator) =>
        WebAuthnKeyJson.Replace("{NAME}", name).Replace("{MIGRATED}", "false")
            .Replace("\"PublicKey\":\"AAAA\"",
                $"\"PublicKey\":\"{Convert.ToBase64String(authenticator.GetCosePublicKey())}\"");
}
