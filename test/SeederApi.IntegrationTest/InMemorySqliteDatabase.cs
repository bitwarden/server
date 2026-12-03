#nullable enable

using Bit.Infrastructure.EntityFramework.Repositories;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Bit.SeederApi.IntegrationTest;

/// <summary>
/// In-memory SQLite databases for tests that use <see cref="DatabaseContext"/> without a test host. Each call to
/// <see cref="OpenWithSchema"/> gives a new, empty database that only its caller uses.
/// </summary>
/// <remarks>
/// EF Core builds the <see cref="DatabaseContext"/> model once and shares it with every service provider in the
/// process. The model's <c>User.Key</c> and <c>User.MasterPassword</c> converters keep the data protector of the
/// provider that built the model. So every registration here uses one in-memory data protection provider that no
/// service provider owns. Disposing a test's service provider does not affect it.
/// </remarks>
internal static class InMemorySqliteDatabase
{
    private static readonly IDataProtectionProvider _dataProtectionProvider = new EphemeralDataProtectionProvider();
    private static readonly Lazy<SqliteConnection> _schemaTemplate = new(CreateSchemaTemplate);
    private static readonly Lock _schemaTemplateLock = new();

    /// <summary>
    /// Registers <see cref="DatabaseContext"/> over <paramref name="connection"/>, with the shared data protection
    /// provider that its model needs.
    /// </summary>
    internal static IServiceCollection AddInMemorySqliteDatabase(this IServiceCollection services, SqliteConnection connection)
    {
        services.AddSingleton(_dataProtectionProvider);
        services.AddDbContext<DatabaseContext>(options => options.UseSqlite(connection));
        return services;
    }

    /// <summary>
    /// Opens a new in-memory database that has the <see cref="DatabaseContext"/> schema and no rows. The caller
    /// owns the connection, and the database lives until the connection closes.
    /// </summary>
    /// <remarks>
    /// The schema is copied with SQLite's backup API from a template database that is created once per process.
    /// </remarks>
    internal static SqliteConnection OpenWithSchema()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();

        // A SqliteConnection is not safe to use from more than one thread at a time.
        lock (_schemaTemplateLock)
        {
            _schemaTemplate.Value.BackupDatabase(connection);
        }

        return connection;
    }

    private static SqliteConnection CreateSchemaTemplate()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();

        using var provider = new ServiceCollection()
            .AddLogging()
            .AddInMemorySqliteDatabase(connection)
            .BuildServiceProvider();
        provider.GetRequiredService<DatabaseContext>().Database.EnsureCreated();

        return connection;
    }
}
