namespace Bit.Core.SecretsManager.TrustPolicies;

/// <summary>
/// A single claim condition. <see cref="Path"/> is a pre-split array of claim path segments.
/// </summary>
public sealed record TrustPolicyCondition(IReadOnlyList<string> Path, string Op, string? Value);

/// <summary>
/// Versioned set of conditions. All conditions must match (AND).
/// </summary>
public sealed record TrustPolicyDocument(int V, IReadOnlyList<TrustPolicyCondition> Conditions);

/// <summary>
/// A trust policy attached to a service account. <see cref="Template"/> must be a known template; anything else (including null) is denied.
/// </summary>
public sealed record TrustPolicy(Guid Id, string? Template, TrustPolicyDocument Document);

public static class TrustPolicyConstants
{
    public const int SchemaVersion = 1;
    public const string OpEquals = "equals";
    /// <summary>Reserved in schema v1; evaluates as no-match until implemented.</summary>
    public const string OpNotIn = "notIn";
    public const string TemplateKubernetes = "kubernetes";
    public const string SubClaim = "sub";
}
