using Bit.Core.Repositories;
using Dapper;
using Microsoft.Data.SqlClient;

#nullable enable

namespace Bit.Infrastructure.Dapper.Repositories;

public abstract class BaseRepository
{
    static BaseRepository()
    {
        SqlMapper.AddTypeHandler(new DateTimeHandler());
        SqlMapper.AddTypeHandler(new JsonCollectionTypeHandler());
    }

    public BaseRepository(string connectionString, string readOnlyConnectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new ArgumentNullException(nameof(connectionString));
        }
        if (string.IsNullOrWhiteSpace(readOnlyConnectionString))
        {
            throw new ArgumentNullException(nameof(readOnlyConnectionString));
        }

        ConnectionString = connectionString;
        ReadOnlyConnectionString = readOnlyConnectionString;
    }

    protected string ConnectionString { get; private set; }
    protected string ReadOnlyConnectionString { get; private set; }

    /// <inheritdoc cref="IBaseRepository.ExecuteInTransactionAsync"/>
    public async Task ExecuteInTransactionAsync(IEnumerable<DatabaseTransactionAction> actions)
    {
        await using var connection = new SqlConnection(ConnectionString);
        await connection.OpenAsync();

        // Disposing the uncommitted transaction rolls it back. An explicit Rollback() throws when the connection
        // is broken, and that exception replaces the original one.
        await using var transaction = await connection.BeginTransactionAsync();
        foreach (var action in actions)
        {
            await action(connection, transaction);
        }

        await transaction.CommitAsync();
    }
}
