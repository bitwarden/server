#nullable enable
using System.Data;
using Bit.Core.KeyManagement.Models.Data;
using Bit.Core.KeyManagement.Repositories;
using Bit.Core.Repositories;
using Bit.Core.Settings;
using Bit.Infrastructure.Dapper.Repositories;
using Dapper;

namespace Bit.Infrastructure.Dapper.KeyManagement.Repositories;

public class UserAsymmetricKeysRepository : BaseRepository, IUserAsymmetricKeysRepository
{
    public UserAsymmetricKeysRepository(GlobalSettings globalSettings)
        : this(globalSettings.SqlServer.ConnectionString, globalSettings.SqlServer.ReadOnlyConnectionString)
    {
    }

    public UserAsymmetricKeysRepository(string connectionString, string readOnlyConnectionString) : base(
        connectionString, readOnlyConnectionString)
    {
    }

    public DatabaseTransactionAction RegenerateUserAsymmetricKeys(UserAsymmetricKeys userAsymmetricKeys)
    {
        return async (connection, transaction) =>
        {
            await connection.ExecuteAsync("[dbo].[UserAsymmetricKeys_Regenerate]",
                new
                {
                    userAsymmetricKeys.UserId,
                    userAsymmetricKeys.PublicKey,
                    PrivateKey = userAsymmetricKeys.UserKeyEncryptedPrivateKey
                }, transaction: transaction, commandType: CommandType.StoredProcedure);
        };
    }
}
