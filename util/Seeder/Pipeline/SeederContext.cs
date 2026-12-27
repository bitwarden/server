using Bit.Core.AdminConsole.Entities;
using Bit.Core.Auth.Entities;
using Bit.Core.Entities;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.Vault.Entities;
using Bit.Seeder.Data;
using Bit.Seeder.Factories;

namespace Bit.Seeder.Pipeline;

/// <summary>
/// Shared mutable state bag passed through every <see cref="IStep"/> and <see cref="IAsyncStep"/> in a pipeline run.
/// WARNING: This class is NOT thread-safe. Each pipeline execution must use its own context instance.
/// Do not share a context instance between concurrent pipeline runs.
/// </summary>
/// <remarks>
/// <para>
/// Steps resolve services from <see cref="Services"/> instead of accessing fixed properties.
/// Use the convenience extension members in <see cref="SeederContextExtensions"/> for common services.
/// </para>
/// <para>
/// <strong>Context Lifecycle:</strong>
/// <list type="number">
/// <item><description>Create fresh context for each pipeline run</description></item>
/// <item><description>Pass to RecipeExecutor.ExecuteAsync()</description></item>
/// <item><description>Steps mutate context progressively</description></item>
/// <item><description>BulkCommitter flushes entity lists to database</description></item>
/// <item><description>Steps marked <see cref="IPostCommitStep"/> run against the committed rows</description></item>
/// <item><description>Return org ID from context</description></item>
/// <item><description>Discard context (do not reuse)</description></item>
/// </list>
/// </para>
/// <para>
/// Use the <c>Require*()</c> methods instead of accessing nullable properties directly —
/// they throw with step-ordering guidance if a prerequisite step hasn't run yet.
/// </para>
/// </remarks>
/// <param name="services">
/// Service provider for resolving dependencies. Steps access services via
/// <see cref="SeederContextExtensions"/> convenience members.
/// </param>
/// <seealso cref="EntityRegistry"/>
/// <seealso cref="BulkCommitter"/>
public sealed class SeederContext(IServiceProvider services)
{
    internal IServiceProvider Services { get; } = services;

    internal Organization? Organization { get; set; }

    /// <summary>
    /// The raw organization key, base64 encoded.
    /// </summary>
    internal string? OrgKey { get; set; }

    internal string? Domain { get; set; }

    internal string? SsoIdentifier { get; set; }

    internal User? Owner { get; set; }

    internal OrganizationUser? OwnerOrgUser { get; set; }

    internal OrganizationApiKey? OrganizationApiKey { get; set; }

    internal List<Organization> Organizations { get; } = [];

    internal List<OrganizationDomain> OrganizationDomains { get; } = [];

    internal List<SsoConfig> SsoConfigs { get; } = [];

    internal List<Policy> Policies { get; } = [];

    internal List<User> Users { get; } = [];

    internal List<OrganizationUser> OrganizationUsers { get; } = [];

    internal List<Cipher> Ciphers { get; } = [];

    internal List<Group> Groups { get; } = [];

    internal List<GroupUser> GroupUsers { get; } = [];

    internal List<Collection> Collections { get; } = [];

    internal List<CollectionUser> CollectionUsers { get; } = [];

    internal List<CollectionGroup> CollectionGroups { get; } = [];

    internal List<CollectionCipher> CollectionCiphers { get; } = [];

    internal List<Folder> Folders { get; } = [];

    internal List<Project> Projects { get; } = [];

    internal List<Secret> Secrets { get; } = [];

    internal List<(Guid ProjectId, Guid SecretId)> ProjectSecrets { get; } = [];

    internal List<SecretVersion> SecretVersions { get; } = [];

    internal EntityRegistry Registry { get; } = new();

    internal GeneratorContext? Generator { get; set; }

    internal Organization RequireOrganization() =>
        Organization ?? throw new InvalidOperationException("Organization not set. Run CreateOrganizationStep first.");

    internal string RequireOrgKey() =>
        OrgKey ?? throw new InvalidOperationException("Organization key not set. Run CreateOwnerStep or CreateRosterStep first.");

    /// <summary>
    /// Makes the organization's keys for its first member, if they do not exist yet, and returns the organization key.
    /// </summary>
    internal string EnsureOrgKey(string memberPublicKey)
    {
        if (OrgKey is null)
        {
            var organization = RequireOrganization();
            var keys = OrganizationSeeder.MakeKeys(memberPublicKey);
            organization.PublicKey = keys.KeyPair.PublicKey;
            organization.PrivateKey = keys.KeyPair.WrappedPrivateKey;
            OrgKey = keys.OrganizationKey;
        }

        return OrgKey;
    }

    internal Guid RequireOrgId() =>
        Organization?.Id ?? throw new InvalidOperationException("Organization not set. Run CreateOrganizationStep first.");

    internal string RequireDomain() =>
        Domain ?? throw new InvalidOperationException("Domain not set. Run CreateOrganizationStep first.");

    internal User RequireOwner() =>
        Owner ?? throw new InvalidOperationException("Owner not set. Run CreateOwnerStep or CreateIndividualUserStep first.");

    internal GeneratorContext RequireGenerator() =>
        Generator ?? throw new InvalidOperationException("Generator not set. Call WithGenerator() / InitGeneratorStep first.");
}
