namespace Bit.Core.KeyManagement.Exceptions;

/// <summary>
/// Stops an account key rotation because the stored account keys are inconsistent. No request can correct this,
/// so it results in 500 Internal Server Error.
/// </summary>
public class AccountKeyRotationDataIntegrityException(AccountKeyRotationFailureReason reason, string message)
    : Exception(message)
{
    public AccountKeyRotationFailureReason Reason { get; } = reason;
}
