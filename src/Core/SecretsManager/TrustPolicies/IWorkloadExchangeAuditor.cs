namespace Bit.Core.SecretsManager.TrustPolicies;

/// <summary>
/// Result of a workload token exchange whose subject token signature has been verified.
/// </summary>
public enum WorkloadExchangeOutcome
{
    Succeeded = 0,

    /// <summary>The signature verified but the token is unusable for the exchange.</summary>
    InvalidToken,

    /// <summary>The signature verified but no trust policy of the service account matched the claims.</summary>
    NoMatchingPolicy,

    /// <summary>The signature verified and a trust policy matched but explicitly denied the exchange.</summary>
    PolicyDenied,

    /// <summary>
    /// The signature verified but the service account's exchange allowance is used up. Audited as a policy denial
    /// (event type PolicyDenied), but aggregated and logged under its own outcome so it stays distinguishable.
    /// </summary>
    RateLimited,
}

/// <summary>
/// Records the outcome of workload token exchanges. The token exchange grant owns the call sites. Implementations
/// must never throw: auditing can never fail an exchange.
/// </summary>
public interface IWorkloadExchangeAuditor
{
    /// <summary>
    /// Records an exchange whose signature has been verified. Only these outcomes may produce events, so
    /// unauthenticated callers cannot write to the event store. Records carry the trust policy id (when one is
    /// known) and the outcome, never token claims or the key id.
    /// </summary>
    Task RecordVerifiedAsync(Guid serviceAccountId, Guid organizationId, Guid? trustPolicyId,
        WorkloadExchangeOutcome outcome);

    /// <summary>
    /// Records a failure that happened before the signature was verified. Metrics and logs only, never an event.
    /// </summary>
    void RecordUnverifiedFailure(WorkloadExchangeUnverifiedFailure reason);
}

public enum WorkloadExchangeUnverifiedFailure
{
    UnknownClient = 0,
    MalformedRequest,
    UnknownIssuer,
    SignatureInvalid,
}
