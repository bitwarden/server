#nullable enable

using System.ComponentModel.DataAnnotations;
using Bit.Core.Entities;
using Bit.Core.Utilities;

namespace Bit.Core.SecretsManager.Entities;

/// <summary>
/// Declares which external OIDC identities (for example a Kubernetes service account) may exchange a
/// decrypt-only key for a Secrets Manager access token for a given service account.
/// </summary>
public class ServiceAccountTrustPolicy : ITableObject<Guid>
{
    public Guid Id { get; set; }
    public Guid ServiceAccountId { get; set; }
    public Guid OrganizationId { get; set; }
    /// <summary>
    /// Encrypted with the organization key.
    /// </summary>
    public string Name { get; set; } = string.Empty;
    [MaxLength(2000)]
    public string IssuerUrl { get; set; } = string.Empty;
    [MaxLength(100)]
    public string Template { get; set; } = string.Empty;
    /// <summary>
    /// Plaintext JSON describing the claim conditions the external token must satisfy.
    /// </summary>
    public string ConditionsJson { get; set; } = "{}";
    public DateTime CreationDate { get; internal set; } = DateTime.UtcNow;
    public DateTime RevisionDate { get; internal set; } = DateTime.UtcNow;

    public void SetNewId()
    {
        if (Id == default)
        {
            Id = CoreHelpers.GenerateComb();
        }
    }
}
