using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Utilities;
using Bit.Core.Models.Api;
using Bit.Core.Settings;
using Bit.Core.Utilities;
using Fido2NetLib.Objects;

namespace Bit.Api.Auth.Models.Response.WebAuthn;

public class WebAuthnCredentialResponseModel : ResponseModel
{
    private const string ResponseObj = "webauthnCredential";

    public WebAuthnCredentialResponseModel(WebAuthnCredential credential,
        GlobalSettings.WebAuthnSettings webAuthnSettings)
        : base(ResponseObj)
    {
        Id = credential.Id.ToString();
        Name = credential.Name;
        PrfStatus = credential.GetPrfStatus();
        Algorithm = WebAuthnCredentialAlgorithms.GetAlgorithm(credential.PublicKey);
        NeedsReview = WebAuthnCredentialAlgorithms.NeedsReview(Algorithm, webAuthnSettings);
        EncryptedUserKey = credential.EncryptedUserKey;
        EncryptedPublicKey = credential.EncryptedPublicKey;
    }

    public string Id { get; set; }
    public string Name { get; set; }
    public WebAuthnPrfStatus PrfStatus { get; set; }
    /// <summary>
    /// The COSE algorithm of the credential public key, serialized as its COSE algorithm identifier, or <c>null</c>
    /// when the key has no readable algorithm.
    /// </summary>
    public COSE.Algorithm? Algorithm { get; set; }
    /// <summary>
    /// Whether the credential's algorithm is in <see cref="GlobalSettings.WebAuthnSettings.AlgorithmsNeedingReview"/>.
    /// Informative only: the credential still works for login.
    /// </summary>
    public bool NeedsReview { get; set; }
    [UnsignedSharedKey]
    [EncryptedStringLength(10000)]
    public string EncryptedUserKey { get; set; }
    [EncryptedString]
    [EncryptedStringLength(2000)]
    public string EncryptedPublicKey { get; set; }
}
