using System.Text.RegularExpressions;

namespace Bit.Core.SecretsManager.TrustPolicies;

/// <summary>
/// Compiles Kubernetes service account input into a single ordinal <c>sub</c> equality condition.
/// </summary>
public static partial class KubernetesTrustPolicyTemplate
{
    private const string SubPrefix = "system:serviceaccount:";

    // RFC 1123 label (namespace): max 63 chars.
    [GeneratedRegex(@"^[a-z0-9]([-a-z0-9]*[a-z0-9])?\z", RegexOptions.CultureInvariant)]
    private static partial Regex LabelRegex();

    public static bool IsValidNamespace(string? value) =>
        !string.IsNullOrEmpty(value) && value.Length <= 63 && LabelRegex().IsMatch(value);

    // RFC 1123 subdomain (service account name): dot-separated labels, max 253 chars.
    public static bool IsValidServiceAccountName(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 253)
        {
            return false;
        }
        foreach (var label in value.Split('.'))
        {
            if (label.Length == 0 || label.Length > 63 || !LabelRegex().IsMatch(label))
            {
                return false;
            }
        }
        return true;
    }

    public static bool TryCompile(string? @namespace, string? serviceAccount, out TrustPolicyDocument? document)
    {
        document = null;
        if (!IsValidNamespace(@namespace) || !IsValidServiceAccountName(serviceAccount))
        {
            return false;
        }

        document = new TrustPolicyDocument(
            TrustPolicyConstants.SchemaVersion,
            [
                new TrustPolicyCondition(
                    [TrustPolicyConstants.SubClaim],
                    TrustPolicyConstants.OpEquals,
                    $"{SubPrefix}{@namespace}:{serviceAccount}")
            ]);
        return true;
    }

    /// <summary>
    /// Re-checks the template invariant: exactly one ordinal <c>sub</c> equals condition of the
    /// form <c>system:serviceaccount:&lt;ns&gt;:&lt;sa&gt;</c> with valid parts.
    /// </summary>
    public static bool SatisfiesInvariants(TrustPolicyDocument document)
    {
        if (document.V != TrustPolicyConstants.SchemaVersion || document.Conditions is not { Count: 1 })
        {
            return false;
        }

        var c = document.Conditions[0];
        if (c.Op != TrustPolicyConstants.OpEquals
            || c.Path is not { Count: 1 }
            || !string.Equals(c.Path[0], TrustPolicyConstants.SubClaim, StringComparison.Ordinal)
            || c.Value is null
            || !c.Value.StartsWith(SubPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        var parts = c.Value[SubPrefix.Length..].Split(':');
        return parts.Length == 2 && IsValidNamespace(parts[0]) && IsValidServiceAccountName(parts[1]);
    }
}
