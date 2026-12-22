namespace Bit.Seeder.Models;

/// <summary>
/// Result of seeding an organization with summary statistics for created users, groups, collections, ciphers, projects, and secrets.
/// </summary>
public record OrganizationSeedResult(
    Guid OrganizationId,
    string? OwnerEmail,
    string? ApiKey,
    string? Password,
    int UsersCount,
    int GroupsCount,
    int CollectionsCount,
    int CiphersCount,
    string? SsoIdentifier,
    SeedCredentials Credentials,
    string? GatewayCustomerId = null,
    string? GatewaySubscriptionId = null,
    int ProjectsCount = 0,
    int SecretsCount = 0)
{
    internal static OrganizationSeedResult From(PipelineExecutionResult result) =>
        new(result.OrganizationId!.Value,
            result.OwnerEmail,
            result.OrganizationApiKey,
            result.Password,
            result.UsersCount,
            result.GroupsCount,
            result.CollectionsCount,
            result.CiphersCount,
            result.SsoIdentifier,
            result.Credentials,
            result.GatewayCustomerId,
            result.GatewaySubscriptionId,
            result.ProjectsCount,
            result.SecretsCount);
}
