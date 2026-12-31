// FIXME: Update this file to be null safe and then delete the line below
#nullable disable

using Bit.Core.Models.Api;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.Enums;
using Bit.Core.SecretsManager.Utilities;

namespace Bit.Api.SecretsManager.Models.Response;

public class BaseSecretResponseModel : ResponseModel
{
    private const string _objectName = "baseSecret";

    /// <param name="secret">The secret to return.</param>
    /// <param name="includeExpiration">
    /// Whether to return the expiration date and status. Pass false while the secret expiration
    /// feature is turned off, so both come back empty.
    /// </param>
    /// <param name="objectName">The name of the response object.</param>
    public BaseSecretResponseModel(Secret secret, bool includeExpiration, string objectName = _objectName) : base(objectName)
    {
        if (secret == null)
        {
            throw new ArgumentNullException(nameof(secret));
        }

        Id = secret.Id;
        OrganizationId = secret.OrganizationId;
        Key = secret.Key;
        Value = secret.Value;
        Note = secret.Note;
        CreationDate = secret.CreationDate;
        RevisionDate = secret.RevisionDate;
        Projects = secret.Projects?.Select(p => new SecretResponseInnerProject(p));

        if (includeExpiration)
        {
            ExpiresAt = secret.ExpiresAt;
            ExpirationStatus = SecretExpiration.GetStatus(secret.ExpiresAt, DateTime.UtcNow);
        }
    }

    public BaseSecretResponseModel(string objectName = _objectName) : base(objectName)
    {
    }

    public BaseSecretResponseModel() : base(_objectName)
    {
    }

    public Guid Id { get; set; }

    public Guid OrganizationId { get; set; }

    public string Key { get; set; }

    public string Value { get; set; }

    public string Note { get; set; }

    public DateTime CreationDate { get; set; }

    public DateTime RevisionDate { get; set; }

    /// <summary>
    /// The date (UTC) after which the secret is considered expired. Empty when no date is set.
    /// </summary>
    public DateTime? ExpiresAt { get; set; }

    /// <summary>
    /// Whether the secret is active, expiring soon or expired. Empty when no date is set.
    /// </summary>
    public SecretExpirationStatus? ExpirationStatus { get; set; }

    public IEnumerable<SecretResponseInnerProject> Projects { get; set; }

    public class SecretResponseInnerProject
    {
        public SecretResponseInnerProject(Project project)
        {
            Id = project.Id;
            Name = project.Name;
        }

        public SecretResponseInnerProject()
        {
        }

        public Guid Id { get; set; }
        public string Name { get; set; }
    }
}
