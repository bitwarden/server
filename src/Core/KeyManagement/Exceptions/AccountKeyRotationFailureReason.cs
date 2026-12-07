namespace Bit.Core.KeyManagement.Exceptions;

/// <summary>
/// Why an account key rotation request was rejected. Reported as a metric, log and trace tag value, so the
/// set of values must stay fixed and must not carry request data.
/// </summary>
public enum AccountKeyRotationFailureReason
{
    UserKeyNotCurrent,
    InvalidUserStateForMasterPasswordRotation,
    InvalidUserStateForTdeRotation,
    InvalidUserStateForKeyConnectorRotation,
    MasterPasswordSaltOrKdfChanged,
    UnlockKeyIdMismatch,
    MissingStoredSignatureKeyPair,
    PublicKeyChanged,
    VerifyingKeyChanged,
    InvalidV1PrivateKeyEncryption,
    InvalidV2PrivateKeyEncryption,
    InvalidSigningKeyEncryption,
    MissingSignatureKeyPair,
    MissingVerifyingKey,
    MissingSignedPublicKey,
    MissingSecurityState,
    MissingCipher,
    MissingFolder,
    MissingSend,
    MissingEmergencyAccess,
    MissingEmergencyAccessKey,
    MissingTrustedDevice,
    MissingTrustedDeviceKeys,
    MissingWebAuthnPrfKey,
    MissingWebAuthnUserKey,
    MissingWebAuthnPublicKey,
    MissingAccountRecoveryKey,
    InvalidAccountRecoveryKey,
    AccountRecoveryKeyRotatedDuringV2Upgrade,
}
