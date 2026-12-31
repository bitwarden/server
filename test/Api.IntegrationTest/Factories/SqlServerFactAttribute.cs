using Xunit;

namespace Bit.Api.IntegrationTest.Factories;

/// <summary>
/// A test that runs against SQL Server through <see cref="SqlServerApiApplicationFactory"/>. It is skipped unless the
/// <c>BW_TEST_SQL_SERVER</c> environment variable is <c>true</c>, because it needs a running SQL Server and
/// <c>globalSettings:sqlServer:connectionString</c> in the Identity user secrets.
/// </summary>
public sealed class SqlServerFactAttribute : FactAttribute
{
    public const string EnvironmentVariable = "BW_TEST_SQL_SERVER";

    public SqlServerFactAttribute()
    {
        if (!IsEnabled)
        {
            Skip = $"Needs SQL Server. To run it, set globalSettings:sqlServer:connectionString in the Identity user " +
                   $"secrets and set the {EnvironmentVariable} environment variable to true.";
        }
    }

    public static bool IsEnabled =>
        string.Equals(Environment.GetEnvironmentVariable(EnvironmentVariable), "true",
            StringComparison.OrdinalIgnoreCase);
}
