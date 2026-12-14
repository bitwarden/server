using Bit.Core.Entities;
using Bit.Core.Models.Api;
using Bit.Core.Settings;

namespace Bit.Api.Auth.Models.Response.TwoFactor;

/// <summary>
/// Response model carrying post-update WebAuthn provider details.
/// </summary>
public class TwoFactorWebAuthnUpdateResponseModel : ResponseModel
{
    public TwoFactorWebAuthnUpdateResponseModel(User user, GlobalSettings.WebAuthnSettings webAuthnSettings)
        : base("twoFactorWebAuthnUpdate")
    {
        WebAuthn = new TwoFactorWebAuthnDetails(user, webAuthnSettings);
    }

    public TwoFactorWebAuthnDetails WebAuthn { get; set; }
}
