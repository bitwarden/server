using System.Text.Json;

namespace Bit.Core.SecretsManager.TrustPolicies;

public interface ITrustPolicyEvaluator
{
    /// <summary>
    /// Returns the id of the first policy matching the validated JWT payload, or null (deny).
    /// Policies are OR-ed; conditions within a policy are AND-ed.
    /// </summary>
    Guid? FindMatchingPolicy(IEnumerable<TrustPolicy> policies, JsonElement payload);
}

public class TrustPolicyEvaluator : ITrustPolicyEvaluator
{
    public Guid? FindMatchingPolicy(IEnumerable<TrustPolicy> policies, JsonElement payload)
    {
        if (payload.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var policy in policies)
        {
            if (Matches(policy, payload))
            {
                return policy.Id;
            }
        }
        return null;
    }

    private static bool Matches(TrustPolicy policy, JsonElement payload)
    {
        var doc = policy.Document;
        if (doc.V != TrustPolicyConstants.SchemaVersion || doc.Conditions is not { Count: > 0 })
        {
            return false;
        }

        // No implicit "custom" policy in the MVP: only a known template is evaluated.
        if (policy.Template != TrustPolicyConstants.TemplateKubernetes
            || !KubernetesTrustPolicyTemplate.SatisfiesInvariants(doc))
        {
            return false;
        }

        foreach (var condition in doc.Conditions)
        {
            if (!ConditionMatches(condition, payload))
            {
                return false;
            }
        }
        return true;
    }

    private static bool ConditionMatches(TrustPolicyCondition condition, JsonElement payload)
    {
        // Only "equals" is implemented; "notIn" is reserved and, like any unknown op, never matches.
        if (condition.Op != TrustPolicyConstants.OpEquals
            || string.IsNullOrEmpty(condition.Value)
            || condition.Path is not { Count: > 0 })
        {
            return false;
        }

        var current = payload;
        foreach (var segment in condition.Path)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(segment, out current))
            {
                return false;
            }
        }

        return current.ValueKind == JsonValueKind.String
            && string.Equals(current.GetString(), condition.Value, StringComparison.Ordinal);
    }
}
