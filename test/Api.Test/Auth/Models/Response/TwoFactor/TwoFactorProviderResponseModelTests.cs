using Bit.Api.Auth.Models.Response.TwoFactor;
using Bit.Core.Auth.Enums;
using Bit.Core.Entities;
using Bit.Test.Common.AutoFixture.Attributes;
using Bit.Test.Common.Fakes;
using Fido2NetLib.Objects;
using Xunit;

namespace Bit.Api.Test.Auth.Models.Response.TwoFactor;

public class TwoFactorProviderResponseModelTests
{
    // A stored WebAuthn key whose public key is not a COSE_Key.
    private const string UnreadableWebAuthnKeyJson =
        "{\"Name\":\"Key\",\"Descriptor\":{\"Id\":\"AAAA\",\"Type\":0,\"Transports\":null}," +
        "\"PublicKey\":\"AAAA\",\"UserHandle\":\"AAAA\",\"SignatureCounter\":0," +
        "\"RegDate\":\"2024-01-01T00:00:00\",\"Migrated\":false," +
        "\"AaGuid\":\"00000000-0000-0000-0000-000000000000\"}";

    [Theory]
    [BitAutoData(false)]
    [BitAutoData(true)]
    public void Ctor_WebAuthnProviderWithMigratedU2fKey_ReturnsES256(bool savedAgain, User user)
    {
        using var authenticator = new FakeWebAuthnAuthenticator(FakeWebAuthnAuthenticator.GetLegacyU2fKeyHandle());
        user.TwoFactorProviders = savedAgain
            ? authenticator.GetResavedMigratedU2fTwoFactorProvidersJson("Security key", 1)
            : authenticator.GetMigratedU2fTwoFactorProvidersJson("Security key", 1);
        var provider = user.GetTwoFactorProvider(TwoFactorProviderType.WebAuthn)!;

        var model = new TwoFactorProviderResponseModel(TwoFactorProviderType.WebAuthn, provider);

        Assert.Equal([COSE.Algorithm.ES256], model.WebAuthnKeyAlgorithms);
    }

    /// <summary>
    /// A key without a readable algorithm is left out, and the provider still loads.
    /// </summary>
    [Theory, BitAutoData]
    public void Ctor_WebAuthnProviderWithUnreadableKey_LeavesKeyOut(User user)
    {
        user.TwoFactorProviders =
            $"{{\"7\":{{\"Enabled\":true,\"MetaData\":{{\"Key1\":{UnreadableWebAuthnKeyJson}}}}}}}";
        var provider = user.GetTwoFactorProvider(TwoFactorProviderType.WebAuthn)!;

        var model = new TwoFactorProviderResponseModel(TwoFactorProviderType.WebAuthn, provider);

        Assert.True(model.Enabled);
        Assert.NotNull(model.WebAuthnKeyAlgorithms);
        Assert.Empty(model.WebAuthnKeyAlgorithms);
    }

    /// <summary>
    /// A stored key that is not a WebAuthn key object is left out, and the provider still loads.
    /// </summary>
    [Theory, BitAutoData]
    public void Ctor_WebAuthnProviderWithMalformedKey_LeavesKeyOut(User user)
    {
        user.TwoFactorProviders = "{\"7\":{\"Enabled\":true,\"MetaData\":{\"Key1\":\"not a key\"}}}";
        var provider = user.GetTwoFactorProvider(TwoFactorProviderType.WebAuthn)!;

        var model = new TwoFactorProviderResponseModel(TwoFactorProviderType.WebAuthn, provider);

        Assert.NotNull(model.WebAuthnKeyAlgorithms);
        Assert.Empty(model.WebAuthnKeyAlgorithms);
    }

    [Theory, BitAutoData]
    public void Ctor_OtherProvider_WebAuthnKeyAlgorithmsNull(User user)
    {
        user.TwoFactorProviders = "{\"1\":{\"Enabled\":true,\"MetaData\":{\"Email\":\"user@example.com\"}}}";
        var provider = user.GetTwoFactorProvider(TwoFactorProviderType.Email)!;

        var model = new TwoFactorProviderResponseModel(TwoFactorProviderType.Email, provider);

        Assert.Null(model.WebAuthnKeyAlgorithms);
    }
}
