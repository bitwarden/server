namespace Bit.Core.Auth.Utilities;

/// <summary>
/// The error messages that the server returns when it cannot save a new WebAuthn credential. Passkey registration and
/// two-step login registration use the same messages, so that clients and support see the same cause for each failure.
/// </summary>
public static class WebAuthnRegistrationErrorMessages
{
    /// <summary>
    /// The user already has the maximum number of WebAuthn credentials for this flow.
    /// </summary>
    public const string MaximumCredentialCountExceeded = "Maximum allowed WebAuthn credential count exceeded.";

    /// <summary>
    /// The server's algorithm allowlist does not include the credential's key algorithm.
    /// </summary>
    public const string AlgorithmNotAllowed = "WebAuthn credential algorithm is not allowed.";

    /// <summary>
    /// fido2-net-lib could not verify the attestation, for example because the challenge or origin does not match.
    /// </summary>
    public const string VerificationFailed = "WebAuthn credential creation failed.";
}
