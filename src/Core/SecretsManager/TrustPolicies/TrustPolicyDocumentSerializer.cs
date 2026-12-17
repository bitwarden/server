using System.Text.Json;

namespace Bit.Core.SecretsManager.TrustPolicies;

/// <summary>
/// Single place that defines how a <see cref="TrustPolicyDocument"/> is stored in
/// <c>ServiceAccountTrustPolicy.ConditionsJson</c>.
/// </summary>
public static class TrustPolicyDocumentSerializer
{
    public static string Serialize(TrustPolicyDocument document) =>
        JsonSerializer.Serialize(document, JsonSerializerOptions.Web);

    public static TrustPolicyDocument? TryDeserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<TrustPolicyDocument>(json, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
