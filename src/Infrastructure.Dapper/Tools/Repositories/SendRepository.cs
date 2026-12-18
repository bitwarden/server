#nullable enable

using System.Data;
using System.Security.Cryptography;
using Bit.Core;
using Bit.Core.Repositories;
using Bit.Core.Settings;
using Bit.Core.Tools.Entities;
using Bit.Core.Tools.Repositories;
using Bit.Infrastructure.Dapper.Repositories;
using Bit.Infrastructure.Dapper.Tools.Helpers;
using Dapper;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;

namespace Bit.Infrastructure.Dapper.Tools.Repositories;

/// <inheritdoc cref="ISendRepository" />
public class SendRepository : Repository<Send, Guid>, ISendRepository
{
    private readonly IDataProtector _dataProtector;
    private readonly ILogger<SendRepository> _logger;

    public SendRepository(GlobalSettings globalSettings, IDataProtectionProvider dataProtectionProvider,
        ILogger<SendRepository> logger)
        : this(globalSettings.SqlServer.ConnectionString, globalSettings.SqlServer.ReadOnlyConnectionString,
            dataProtectionProvider, logger)
    {
    }

    public SendRepository(string connectionString, string readOnlyConnectionString,
        IDataProtectionProvider dataProtectionProvider, ILogger<SendRepository> logger)
        : base(connectionString, readOnlyConnectionString)
    {
        _dataProtector = dataProtectionProvider.CreateProtector(Constants.DatabaseFieldProtectorPurpose);
        _logger = logger;
    }

    public override async Task<Send?> GetByIdAsync(Guid id)
    {
        var send = await base.GetByIdAsync(id);
        if (send == null)
        {
            return null;
        }

        return UnprotectData(send) ? send : null;
    }

    /// <inheritdoc />
    public async Task<ICollection<Send>> GetManyByUserIdAsync(Guid userId)
    {
        using (var connection = new SqlConnection(ConnectionString))
        {
            var results = await connection.QueryAsync<Send>(
                $"[{Schema}].[Send_ReadByUserId]",
                new { UserId = userId },
                commandType: CommandType.StoredProcedure);

            return results.Where(UnprotectData).ToList();
        }
    }

    /// <inheritdoc />
    public async Task<ICollection<Send>> GetManyByOrganizationIdAsync(Guid organizationId)
    {
        using (var connection = new SqlConnection(ConnectionString))
        {
            var results = await connection.QueryAsync<Send>(
                $"[{Schema}].[Send_ReadByOrganizationId]",
                new { OrganizationId = organizationId },
                commandType: CommandType.StoredProcedure);

            return results.Where(UnprotectData).ToList();
        }
    }

    /// <inheritdoc />
    public async Task<ICollection<Send>> GetManyFileSendsByUserIdAsync(Guid userId)
    {
        using (var connection = new SqlConnection(ConnectionString))
        {
            var results = await connection.QueryAsync<Send>(
                $"[{Schema}].[Send_ReadFilesByUserId]",
                new { UserId = userId },
                commandType: CommandType.StoredProcedure);

            return results.Where(UnprotectData).ToList();
        }
    }

    /// <inheritdoc />
    public async Task<ICollection<Send>> GetManyFileSendsByOrganizationIdAsync(Guid organizationId)
    {
        using (var connection = new SqlConnection(ConnectionString))
        {
            var results = await connection.QueryAsync<Send>(
                $"[{Schema}].[Send_ReadFilesByOrganizationId]",
                new { OrganizationId = organizationId },
                commandType: CommandType.StoredProcedure);

            return results.Where(UnprotectData).ToList();
        }
    }

    /// <inheritdoc />
    public async Task<ICollection<Send>> GetManyByDeletionDateAsync(DateTime deletionDateBefore)
    {
        using (var connection = new SqlConnection(ConnectionString))
        {
            var results = await connection.QueryAsync<Send>(
                $"[{Schema}].[Send_ReadByDeletionDateBefore]",
                new { DeletionDate = deletionDateBefore },
                commandType: CommandType.StoredProcedure);

            // Don't filter or decrypt here — the cleanup job needs to see every row
            // (including unrecoverable ones) so it can delete them.
            return results.ToList();
        }
    }

    public override async Task<Send> CreateAsync(Send send)
    {
        await ProtectDataAndSaveAsync(send, async () => await base.CreateAsync(send));
        return send;
    }

    public override async Task ReplaceAsync(Send send)
    {
        await ProtectDataAndSaveAsync(send, async () => await base.ReplaceAsync(send));
    }

    /// <inheritdoc />
    public DatabaseTransactionAction UpdateForKeyRotation(Guid userId, IEnumerable<Send> sends)
    {
        return async (dbConnection, dbTransaction) =>
        {
            var connection = (SqlConnection)dbConnection;
            var transaction = (SqlTransaction)dbTransaction;

            // Protect all sends before bulk update
            var sendsList = sends.ToList();
            foreach (var send in sendsList)
            {
                ProtectData(send);
            }

            // Create temp table
            var sqlCreateTemp = @"
                            SELECT TOP 0 *
                            INTO #TempSend
                            FROM [dbo].[Send]";

            await using (var cmd = new SqlCommand(sqlCreateTemp, connection, transaction))
            {
                cmd.ExecuteNonQuery();
            }

            // Bulk copy data into temp table
            using (var bulkCopy = new SqlBulkCopy(connection, SqlBulkCopyOptions.KeepIdentity, transaction))
            {
                bulkCopy.DestinationTableName = "#TempSend";
                var sendsTable = sendsList.ToDataTable();
                foreach (DataColumn col in sendsTable.Columns)
                {
                    bulkCopy.ColumnMappings.Add(col.ColumnName, col.ColumnName);
                }

                sendsTable.PrimaryKey = new DataColumn[] { sendsTable.Columns[0] };
                await bulkCopy.WriteToServerAsync(sendsTable);
            }

            // Update send table from temp table
            var sql = @"
                UPDATE
                    [dbo].[Send]
                SET
                    [Key] = TS.[Key],
                    [RevisionDate] = TS.[RevisionDate]
                FROM
                    [dbo].[Send] S
                INNER JOIN
                    #TempSend TS ON S.Id = TS.Id
                WHERE
                    S.[UserId] = @UserId
                DROP TABLE #TempSend";

            await using (var cmd = new SqlCommand(sql, connection, transaction))
            {
                cmd.Parameters.Add("@UserId", SqlDbType.UniqueIdentifier).Value = userId;
                cmd.ExecuteNonQuery();
            }

            foreach (var send in sendsList)
            {
                UnprotectData(send);
            }
        };
    }

    public async Task UpdateManyDisabledAsync(IEnumerable<Guid> ids, bool disabled)
    {
        using var connection = new SqlConnection(ConnectionString);
        await connection.ExecuteAsync(
            $"[{Schema}].[Send_UpdateDisabledByIds]",
            new { Ids = ids.ToGuidIdArrayTVP(), Disabled = disabled, RevisionDate = DateTime.UtcNow },
            commandType: CommandType.StoredProcedure);
    }

    public async Task<IEnumerable<Guid>> GetIdsByOrganizationIdAsync(Guid organizationId)
    {
        using var connection = new SqlConnection(ConnectionString);
        var sendIds = await connection.QueryAsync<Guid>(
            $"[{Schema}].[Send_ReadIdsByOrganizationId]",
            new { OrganizationId = organizationId },
            commandType: CommandType.StoredProcedure);
        return sendIds;
    }

    public async Task<ICollection<Send>> GetManyByIdsAsync(IEnumerable<Guid> ids)
    {
        using var connection = new SqlConnection(ConnectionString);
        var results = await connection.QueryAsync<Send>(
            $"[{Schema}].[Send_ReadByIds]",
            new { Ids = ids.ToGuidIdArrayTVP() },
            commandType: CommandType.StoredProcedure);
        return results.Where(UnprotectData).ToList();
    }

    /// <inheritdoc />
    public async Task<ICollection<Send>> GetManyItemSendsWithDeletedCipherAsync()
    {
        using var connection = new SqlConnection(ConnectionString);
        var results = await connection.QueryAsync<Send>(
            $"[{Schema}].[Send_ReadItemSendsWithDeletedCipher]",
            commandType: CommandType.StoredProcedure);

        // Not decrypted here: the caller only deletes these Sends, so a Send whose Emails cannot be
        // unprotected must still be removed.
        return results.ToList();
    }

    /// <inheritdoc />
    public async Task<ICollection<Send>> GetManyItemSendsPageAsync(Guid? afterId, int take)
    {
        using var connection = new SqlConnection(ConnectionString);
        var results = await connection.QueryAsync<Send>(
            $"[{Schema}].[Send_ReadItemSendsPage]",
            new { AfterId = afterId, Take = take },
            commandType: CommandType.StoredProcedure);

        // Don't unprotect here: the reconciler only reads Id, UserId and Data, and must see every row.
        return results.ToList();
    }

    /// <inheritdoc />
    public async Task<ICollection<Send>> GetManyItemSendsByUserIdsAsync(IEnumerable<Guid> userIds)
    {
        using var connection = new SqlConnection(ConnectionString);
        var results = await connection.QueryAsync<Send>(
            $"[{Schema}].[Send_ReadItemSendsByUserIds]",
            new { UserIds = userIds.ToGuidIdArrayTVP() },
            commandType: CommandType.StoredProcedure);

        // Don't unprotect here: the reconciler only reads Id, UserId and Data, and must see every row.
        return results.ToList();
    }

    private async Task ProtectDataAndSaveAsync(Send send, Func<Task> saveTask)
    {
        if (send == null)
        {
            await saveTask();
            return;
        }

        // Capture original value
        var emails = send.Emails;

        // Protect value
        ProtectData(send);

        // Save
        await saveTask();

        // Restore original value
        send.Emails = emails;
    }

    private void ProtectData(Send send)
    {
        if (string.IsNullOrWhiteSpace(send.Emails) ||
            send.Emails.StartsWith(Constants.DatabaseFieldProtectedPrefix))
        {
            return;
        }

        send.Emails = string.Concat(Constants.DatabaseFieldProtectedPrefix,
            _dataProtector.Protect(send.Emails));
    }

    private bool UnprotectData(Send send)
    {
        if (string.IsNullOrWhiteSpace(send.Emails) || !send.Emails.StartsWith(Constants.DatabaseFieldProtectedPrefix))
        {
            return true;
        }

        try
        {
            send.Emails = _dataProtector.Unprotect(
                send.Emails.Substring(Constants.DatabaseFieldProtectedPrefix.Length));
            return true;
        }
        catch (CryptographicException ex)
        {
            if (send.Emails.Length == 4000)
            {
                _logger.LogError(ex, "Emails column for Send {SendId} is max length and may have been truncated.", send.Id);
            }
            else
            {
                _logger.LogError(ex, "Failed to unprotect Emails for Send {SendId}.", send.Id);
            }
            throw;
        }
    }
}
