using Bit.Core.Exceptions;

namespace Bit.Core.KeyManagement.Exceptions;

/// <summary>
/// Rejects an account key rotation request with 422 Unprocessable Entity.
/// </summary>
public class AccountKeyRotationException(AccountKeyRotationFailureReason reason, string message)
    : UnprocessableEntityException(message)
{
    public AccountKeyRotationFailureReason Reason { get; } = reason;
}
