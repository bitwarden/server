// FIXME: Update this file to be null safe and then delete the line below
#nullable disable

using System.ComponentModel.DataAnnotations;
using Bit.Core.Models.Api;
using Fido2NetLib;

namespace Bit.Api.Auth.Models.Response.WebAuthn;

public class WebAuthnCredentialCreateOptionsResponseModel : ResponseModel
{
    private const string ResponseObj = "webauthnCredentialCreateOptions";

    public WebAuthnCredentialCreateOptionsResponseModel() : base(ResponseObj)
    {
    }

    [Required]
    public CredentialCreateOptions Options { get; set; }

    [Required]
    public string Token { get; set; }

    /// <summary>
    /// Whether the server leaves out at least one key algorithm that it normally accepts. A client can use it to
    /// explain why an authenticator could not create a credential.
    /// </summary>
    public bool HasExcludedAlgorithms { get; set; }
}
