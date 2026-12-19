using Fido2NetLib;

namespace Bit.Core.Auth.Services;

/// <summary>
/// Applies the WebAuthn algorithm allowlist in <c>globalSettings:fido2:allowedAlgorithms</c> to passkey and
/// two-factor WebAuthn credentials.
/// </summary>
/// <remarks>
/// fido2-net-lib imports a credential public key while it parses the data, before it compares the key algorithm with
/// the request. For an EdDSA key, that import runs libsodium. Callers must use this policy before they send
/// credential data to <see cref="IFido2"/>, so that libsodium never runs for an algorithm that is not allowed.
/// When the allowlist is not configured, the policy allows all algorithms and does not parse the credential data.
/// </remarks>
public interface IWebAuthnAlgorithmPolicy
{
    /// <summary>
    /// The algorithms to advertise in the <c>pubKeyCredParams</c> of a credential creation request.
    /// </summary>
    IReadOnlyList<PubKeyCredParam> PubKeyCredParams { get; }

    /// <summary>
    /// Checks the attestation of a new credential: the credential public key, the attestation statement algorithm,
    /// and the attestation certificate keys.
    /// </summary>
    /// <returns><c>true</c> when the allowlist permits the attestation; <c>false</c> when it does not, or when the
    /// attestation is malformed.</returns>
    bool IsAttestationAllowed(AuthenticatorAttestationRawResponse attestationResponse);

    /// <summary>
    /// Checks a stored COSE-encoded credential public key before an assertion is verified with it.
    /// </summary>
    /// <returns><c>true</c> when the allowlist permits the key; <c>false</c> when it does not, or when the key is
    /// malformed.</returns>
    bool IsCredentialPublicKeyAllowed(byte[]? credentialPublicKey);

    /// <summary>
    /// Checks a stored COSE-encoded credential public key before the server offers it in the allowCredentials list
    /// of a two-factor challenge. This check applies the same rules as <see cref="IsCredentialPublicKeyAllowed"/>,
    /// but it logs a skipped key at Information level, because the server did not receive an assertion.
    /// </summary>
    /// <returns><c>true</c> when the allowlist permits the key; <c>false</c> when it does not, or when the key is
    /// malformed.</returns>
    bool IsCredentialPublicKeyAllowedForChallenge(byte[]? credentialPublicKey);

    /// <summary>
    /// Checks the authenticator data of an assertion before it is verified. fido2-net-lib parses the attested
    /// credential data of an assertion and imports its public key before it verifies the signature. Authenticators
    /// do not send attested credential data in an assertion, so the policy rejects an assertion that contains it.
    /// </summary>
    /// <returns><c>true</c> when the allowlist permits the assertion; <c>false</c> when the authenticator data
    /// contains attested credential data, or when it is malformed.</returns>
    bool IsAssertionAllowed(AuthenticatorAssertionRawResponse assertionResponse);
}
