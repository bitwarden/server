namespace Bit.Seeder.Data.Static;

internal static class SecretServices
{
    private static readonly string[] _names =
    [
        "payments-api",
        "identity-api",
        "orders-api",
        "notifications-worker",
        "search-indexer",
        "customer-portal",
        "billing-worker",
        "inventory-api",
        "reporting-jobs",
        "data-pipeline",
        "mobile-gateway",
        "admin-console",
        "shipping-api",
        "media-processor",
        "audit-service",
        "build-agents"
    ];

    private static readonly string[] _environments = ["production", "staging", "development"];

    internal static int ProjectsPerService => _environments.Length;

    internal static string ProjectName(int projectIndex)
    {
        var (service, environment) = At(projectIndex);

        return $"{service} ({environment})";
    }

    internal static string MachineAccountName(int machineAccountIndex)
    {
        var (service, environment) = At(machineAccountIndex);

        return $"{service}-{environment}";
    }

    private static (string Service, string Environment) At(int index)
    {
        var service = index / _environments.Length;
        var pass = service / _names.Length;
        var name = _names[service % _names.Length];

        return (pass == 0 ? name : $"{name}-{pass + 1}", _environments[index % _environments.Length]);
    }
}
