#nullable enable

using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Bit.Core.SecretsManager.TrustPolicies;
using Bit.Core.Utilities;

namespace Bit.Api.SecretsManager.Models.Request;

/// <summary>
/// Raw claim conditions are deliberately not accepted; the server compiles them from the template input.
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public class ServiceAccountTrustPolicyCreateRequestModel
{
    [Required]
    [EncryptedString]
    [EncryptedStringLength(1000)]
    public string Name { get; set; } = string.Empty;

    [Required]
    [StringLength(TrustPolicyIssuerValidator.MaxLength)]
    public string IssuerUrl { get; set; } = string.Empty;

    /// <summary>
    /// Only "kubernetes" is supported.
    /// </summary>
    [Required]
    [StringLength(100)]
    public string Template { get; set; } = string.Empty;

    [Required]
    [StringLength(63)]
    public string Namespace { get; set; } = string.Empty;

    [Required]
    [StringLength(253)]
    public string ServiceAccount { get; set; } = string.Empty;
}
