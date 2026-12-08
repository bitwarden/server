using Fido2NetLib;

namespace Bit.Core.Auth.Utilities;

/// <summary>
/// The key algorithms that the server accepts when a user registers a WebAuthn credential.
/// </summary>
public static class WebAuthnCredentialAlgorithms
{
    /// <summary>
    /// The accepted algorithms, from most to least preferred. An authenticator creates the credential with the first
    /// algorithm in this list that it supports, and the server rejects a credential whose algorithm is not in the list.
    /// </summary>
    public static IReadOnlyList<PubKeyCredParam> PreferenceOrder { get; } =
    [
        PubKeyCredParam.ES512,
        PubKeyCredParam.ES384,
        PubKeyCredParam.PS512,
        PubKeyCredParam.PS384,
        PubKeyCredParam.PS256,
        PubKeyCredParam.RS512,
        PubKeyCredParam.RS384,
        PubKeyCredParam.RS256,
        PubKeyCredParam.Ed25519,
        PubKeyCredParam.ES256,
    ];
}
