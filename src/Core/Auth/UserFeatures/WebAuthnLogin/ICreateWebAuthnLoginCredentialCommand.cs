using Bit.Core.Auth.Entities;
using Bit.Core.Entities;
using Fido2NetLib;

namespace Bit.Core.Auth.UserFeatures.WebAuthnLogin;

public interface ICreateWebAuthnLoginCredentialCommand
{
    /// <summary>
    /// Verifies a passkey attestation and saves the new passkey for the user.
    /// </summary>
    /// <returns>The saved passkey.</returns>
    /// <exception cref="Bit.Core.Exceptions.BadRequestException">
    /// The user already has the maximum number of passkeys, the server's algorithm allowlist does not include the
    /// passkey's key algorithm, or fido2-net-lib cannot verify the attestation. The message is one of
    /// <see cref="Bit.Core.Auth.Utilities.WebAuthnRegistrationErrorMessages"/>.
    /// </exception>
    public Task<WebAuthnCredential> CreateWebAuthnLoginCredentialAsync(User user, string name, CredentialCreateOptions options, AuthenticatorAttestationRawResponse attestationResponse, bool supportsPrf, string? encryptedUserKey = null, string? encryptedPublicKey = null, string? encryptedPrivateKey = null);
}
