using Bit.Core.AdminConsole.Entities;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models;
using Bit.Core.Auth.Utilities;
using Bit.Core.Entities;
using Bit.Core.Models.Api;
using Bit.Core.Settings;

namespace Bit.Api.Auth.Models.Response.TwoFactor;

public class TwoFactorProviderResponseModel : ResponseModel
{
    private const string ResponseObj = "twoFactorProvider";

    public TwoFactorProviderResponseModel(TwoFactorProviderType type, TwoFactorProvider provider,
        GlobalSettings.WebAuthnSettings webAuthnSettings)
        : base(ResponseObj)
    {
        if (provider == null)
        {
            throw new ArgumentNullException(nameof(provider));
        }

        Enabled = provider.Enabled;
        Type = type;
        WebAuthnKeysNeedReview = GetWebAuthnKeysNeedReview(type, provider, webAuthnSettings);
    }

    public TwoFactorProviderResponseModel(TwoFactorProviderType type, User user,
        GlobalSettings.WebAuthnSettings webAuthnSettings)
        : base(ResponseObj)
    {
        if (user == null)
        {
            throw new ArgumentNullException(nameof(user));
        }

        var provider = user.GetTwoFactorProvider(type);
        Enabled = provider?.Enabled ?? false;
        Type = type;
        WebAuthnKeysNeedReview = GetWebAuthnKeysNeedReview(type, provider, webAuthnSettings);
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
    /// Whether one or more of the provider's WebAuthn keys use an algorithm in
    /// <see cref="GlobalSettings.WebAuthnSettings.AlgorithmsNeedingReview"/>. Informative only: the keys still work
    /// for login. <c>null</c> for providers other than WebAuthn.
    /// </summary>
    public bool? WebAuthnKeysNeedReview { get; set; }

    private static bool? GetWebAuthnKeysNeedReview(TwoFactorProviderType type, TwoFactorProvider? provider,
        GlobalSettings.WebAuthnSettings settings)
    {
        if (type != TwoFactorProviderType.WebAuthn)
        {
            return null;
        }

        if (provider?.MetaData is null)
        {
            return false;
        }

        return provider.MetaData
            .Where(k => WebAuthnKeyName.IsKeyName(k.Key))
            .Any(k => KeyNeedsReview(k.Value, settings));
    }

    private static bool KeyNeedsReview(object storedKey, GlobalSettings.WebAuthnSettings settings)
    {
        try
        {
            var key = new TwoFactorProvider.WebAuthnData((dynamic)storedKey);
            var algorithm = WebAuthnCredentialAlgorithms.GetAlgorithm(key.PublicKey);
            return WebAuthnCredentialAlgorithms.NeedsReview(algorithm, settings);
        }
        // The provider list loads every provider of the user, so one stored key that cannot be read must not fail it.
        catch (Exception)
        {
            return false;
        }
    }
}
