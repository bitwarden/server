namespace Bit.Seeder.Models;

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
    int SecretsCount = 0,
    int MachineAccountsCount = 0)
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
            result.SecretsCount,
            result.MachineAccountsCount);
}
