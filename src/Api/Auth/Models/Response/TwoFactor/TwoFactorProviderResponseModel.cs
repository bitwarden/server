using Bit.Core.AdminConsole.Entities;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models;
using Bit.Core.Auth.Utilities;
using Bit.Core.Entities;
using Bit.Core.Models.Api;
using Fido2NetLib.Objects;

namespace Bit.Api.Auth.Models.Response.TwoFactor;

public class TwoFactorProviderResponseModel : ResponseModel
{
    private const string ResponseObj = "twoFactorProvider";

    public TwoFactorProviderResponseModel(TwoFactorProviderType type, TwoFactorProvider provider)
        : base(ResponseObj)
    {
        if (provider == null)
        {
            throw new ArgumentNullException(nameof(provider));
        }

        Enabled = provider.Enabled;
        Type = type;
        WebAuthnKeyAlgorithms = GetWebAuthnKeyAlgorithms(type, provider);
    }

    public TwoFactorProviderResponseModel(TwoFactorProviderType type, User user)
        : base(ResponseObj)
    {
        if (user == null)
        {
            throw new ArgumentNullException(nameof(user));
        }

        var provider = user.GetTwoFactorProvider(type);
        Enabled = provider?.Enabled ?? false;
        Type = type;
        WebAuthnKeyAlgorithms = GetWebAuthnKeyAlgorithms(type, provider);
    }

    public TwoFactorProviderResponseModel(TwoFactorProviderType type, Organization organization)
        : base(ResponseObj)
    {
        if (organization == null)
        {
            throw new ArgumentNullException(nameof(organization));
        }

        var provider = organization.GetTwoFactorProvider(type);
        Enabled = provider?.Enabled ?? false;
        Type = type;
    }

    public bool Enabled { get; set; }
    public TwoFactorProviderType Type { get; set; }

    /// <summary>
    /// The COSE algorithms of the provider's WebAuthn keys, serialized as COSE algorithm identifiers. A key without a
    /// readable algorithm is left out. <c>null</c> for providers other than WebAuthn.
    /// </summary>
    public IReadOnlyList<COSE.Algorithm>? WebAuthnKeyAlgorithms { get; set; }

    private static IReadOnlyList<COSE.Algorithm>? GetWebAuthnKeyAlgorithms(
        TwoFactorProviderType type, TwoFactorProvider? provider)
    {
        if (type != TwoFactorProviderType.WebAuthn || provider?.MetaData is null)
        {
            return null;
        }

        return provider.MetaData
            .Where(k => k.Key.StartsWith("Key"))
            .Select(k => GetWebAuthnKeyAlgorithm(k.Value))
            .OfType<COSE.Algorithm>()
            .ToList();
    }

    private static COSE.Algorithm? GetWebAuthnKeyAlgorithm(object storedKey)
    {
        try
        {
            var key = new TwoFactorProvider.WebAuthnData((dynamic)storedKey);
            return key.PublicKey is null ? null : WebAuthnCredentialAlgorithms.GetAlgorithm(key.PublicKey);
        }
        // The provider list loads every provider of the user, so one stored key that cannot be read must not fail it.
        catch (Exception)
        {
            return null;
        }
    }
}
