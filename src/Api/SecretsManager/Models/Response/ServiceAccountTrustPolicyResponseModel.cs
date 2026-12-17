#nullable enable

using Bit.Core.Models.Api;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.TrustPolicies;

namespace Bit.Api.SecretsManager.Models.Response;

public class ServiceAccountTrustPolicyResponseModel : ResponseModel
{
    private const string _objectName = "serviceAccountTrustPolicy";
    private const string SubPrefix = "system:serviceaccount:";

    public ServiceAccountTrustPolicyResponseModel(ServiceAccountTrustPolicy policy) : base(_objectName)
    {
        Id = policy.Id;
        ServiceAccountId = policy.ServiceAccountId;
        OrganizationId = policy.OrganizationId;
        Name = policy.Name;
        IssuerUrl = policy.IssuerUrl;
        Template = policy.Template;
        CreationDate = policy.CreationDate;
        RevisionDate = policy.RevisionDate;

        // Only the template inputs are exposed, never the compiled conditions.
        var document = TrustPolicyDocumentSerializer.TryDeserialize(policy.ConditionsJson);
        if (document != null && KubernetesTrustPolicyTemplate.SatisfiesInvariants(document))
        {
            var parts = document.Conditions[0].Value![SubPrefix.Length..].Split(':');
            Namespace = parts[0];
            ServiceAccount = parts[1];
        }
    }

    public Guid Id { get; set; }
    public Guid ServiceAccountId { get; set; }
    public Guid OrganizationId { get; set; }
    public string Name { get; set; }
    public string IssuerUrl { get; set; }
    public string Template { get; set; }
    public string? Namespace { get; set; }
    public string? ServiceAccount { get; set; }
    public DateTime CreationDate { get; set; }
    public DateTime RevisionDate { get; set; }
}
