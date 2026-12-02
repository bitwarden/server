using Bit.Core.Exceptions;

namespace Bit.Core.KeyManagement.Exceptions;

/// <summary>
/// Rejects an account key rotation request with 409 Conflict. The client must sync before it retries.
/// </summary>
public class AccountKeyRotationConflictException(AccountKeyRotationFailureReason reason, string message)
    : ConflictException(message)
{
    public AccountKeyRotationFailureReason Reason { get; } = reason;
}
