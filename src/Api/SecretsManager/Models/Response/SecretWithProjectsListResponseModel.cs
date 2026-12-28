// FIXME: Update this file to be null safe and then delete the line below
#nullable disable

using Bit.Core.Models.Api;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.Enums;
using Bit.Core.SecretsManager.Models.Data;
using Bit.Core.SecretsManager.Utilities;

namespace Bit.Api.SecretsManager.Models.Response;

public class SecretWithProjectsListResponseModel : ResponseModel
{
    private const string _objectName = "SecretsWithProjectsList";

    /// <param name="secrets">The secrets to list.</param>
    /// <param name="includeExpiration">
    /// Whether to return each secret's expiration date and status. Pass false while the secret
    /// expiration feature is turned off, so both come back empty.
    /// </param>
    public SecretWithProjectsListResponseModel(IEnumerable<SecretPermissionDetails> secrets, bool includeExpiration)
        : base(_objectName)
    {
        // One shared "now" so every secret in the list is judged against the same moment.
        var utcNow = DateTime.UtcNow;
        Secrets = secrets.Select(s => new SecretsWithProjectsInnerSecret(s, includeExpiration, utcNow));
        Projects = secrets.SelectMany(s => s.Secret.Projects).DistinctBy(p => p.Id).Select(p => new SecretWithProjectsInnerProject(p));
    }

    public SecretWithProjectsListResponseModel() : base(_objectName)
    {
    }

    public IEnumerable<SecretsWithProjectsInnerSecret> Secrets { get; set; }
    public IEnumerable<SecretWithProjectsInnerProject> Projects { get; set; }

    public class SecretWithProjectsInnerProject
    {
        public SecretWithProjectsInnerProject(Project project)
        {
            Id = project.Id;
            Name = project.Name;
        }

        public SecretWithProjectsInnerProject()
        {
        }

        public Guid Id { get; set; }
        public string Name { get; set; }
    }

    public class SecretsWithProjectsInnerSecret
    {
        public SecretsWithProjectsInnerSecret(SecretPermissionDetails secret, bool includeExpiration,
            DateTime utcNow)
        {
            if (includeExpiration)
            {
                ExpiresAt = secret.Secret.ExpiresAt;
                ExpirationStatus = SecretExpiration.GetStatus(secret.Secret.ExpiresAt, utcNow);
            }

            Id = secret.Secret.Id;
            OrganizationId = secret.Secret.OrganizationId;
            Key = secret.Secret.Key;
            CreationDate = secret.Secret.CreationDate;
            RevisionDate = secret.Secret.RevisionDate;
            Projects = secret.Secret.Projects?.Select(p => new SecretWithProjectsInnerProject(p));
            Read = secret.Read;
            Write = secret.Write;
        }

        public SecretsWithProjectsInnerSecret()
        {
        }

        public Guid Id { get; set; }

        public Guid OrganizationId { get; set; }

        public string Key { get; set; }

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

        public IEnumerable<SecretWithProjectsInnerProject> Projects { get; set; }
        public bool Read { get; set; }
        public bool Write { get; set; }
    }
}


