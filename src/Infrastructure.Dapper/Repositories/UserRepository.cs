using System.Data;
using System.Text.Json;
using Bit.Core;
using Bit.Core.Billing.Premium.Models;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.KeyManagement.Kdf;
using Bit.Core.KeyManagement.Models.Data;
using Bit.Core.Models.Data;
using Bit.Core.Repositories;
using Bit.Core.Settings;
using Bit.Core.Utilities;
using Dapper;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;

namespace Bit.Infrastructure.Dapper.Repositories;

public class UserRepository : Repository<User, Guid>, IUserRepository
{
    private readonly IDataProtector _dataProtector;

    public UserRepository(
        GlobalSettings globalSettings,
        IDataProtectionProvider dataProtectionProvider)
        : base(globalSettings.SqlServer.ConnectionString, globalSettings.SqlServer.ReadOnlyConnectionString)
    {
        _dataProtector = dataProtectionProvider.CreateProtector(Constants.DatabaseFieldProtectorPurpose);
    }

    public override async Task<User?> GetByIdAsync(Guid id)
    {
        var user = await base.GetByIdAsync(id);
        UnprotectData(user);
        return user;
    }

    public async Task<User?> GetByGatewayCustomerIdAsync(string gatewayCustomerId)
    {
        using (var connection = new SqlConnection(ConnectionString))
        {
            var results = await connection.QueryAsync<User>(
                "[dbo].[User_ReadByGatewayCustomerId]",
                new { GatewayCustomerId = gatewayCustomerId },
                commandType: CommandType.StoredProcedure);

            UnprotectData(results);
            return results.FirstOrDefault();
        }
    }

    public async Task<User?> GetByGatewaySubscriptionIdAsync(string gatewaySubscriptionId)
    {
        using (var connection = new SqlConnection(ConnectionString))
        {
            var results = await connection.QueryAsync<User>(
                "[dbo].[User_ReadByGatewaySubscriptionId]",
                new { GatewaySubscriptionId = gatewaySubscriptionId },
                commandType: CommandType.StoredProcedure);

            UnprotectData(results);
            return results.FirstOrDefault();
        }
    }

    public async Task<User?> GetByEmailAsync(string email)
    {
        using (var connection = new SqlConnection(ConnectionString))
        {
            var results = await connection.QueryAsync<User>(
                $"[{Schema}].[{Table}_ReadByEmail]",
                new { Email = email },
                commandType: CommandType.StoredProcedure);

            UnprotectData(results);
            return results.SingleOrDefault();
        }
    }

    public async Task<IEnumerable<User>> GetManyByEmailsAsync(IEnumerable<string> emails)
    {
        var emailTable = new DataTable();
        emailTable.Columns.Add("Email", typeof(string));
        foreach (var email in emails)
        {
            emailTable.Rows.Add(email);
        }

        using (var connection = new SqlConnection(ConnectionString))
        {
            var results = await connection.QueryAsync<User>(
                $"[{Schema}].[{Table}_ReadByEmails]",
                new { Emails = emailTable.AsTableValuedParameter("dbo.EmailArray") },
                commandType: CommandType.StoredProcedure);

            UnprotectData(results);
            return results.ToList();
        }
    }

    public async Task<User?> GetBySsoUserAsync(string externalId, Guid? organizationId)
    {
        using (var connection = new SqlConnection(ConnectionString))
        {
            var results = await connection.QueryAsync<User>(
                $"[{Schema}].[{Table}_ReadBySsoUserOrganizationIdExternalId]",
                new { OrganizationId = organizationId, ExternalId = externalId },
                commandType: CommandType.StoredProcedure);

            UnprotectData(results);
            return results.SingleOrDefault();
        }
    }

    public async Task<UserKdfInformation?> GetKdfInformationByEmailAsync(string email)
    {
        using (var connection = new SqlConnection(ConnectionString))
        {
            var results = await connection.QueryAsync<UserKdfInformation>(
                $"[{Schema}].[{Table}_ReadKdfByEmail]",
                new { Email = email },
                commandType: CommandType.StoredProcedure);

            return results.SingleOrDefault();
        }
    }

    public async Task<ICollection<User>> SearchAsync(string email, int skip, int take)
    {
        using (var connection = new SqlConnection(ReadOnlyConnectionString))
        {
            var results = await connection.QueryAsync<User>(
                $"[{Schema}].[{Table}_Search]",
                new { Email = email, Skip = skip, Take = take },
                commandType: CommandType.StoredProcedure,
                commandTimeout: 120);

            UnprotectData(results);
            return results.ToList();
        }
    }

    public async Task<ICollection<User>> GetManyByPremiumAsync(bool premium)
    {
        using (var connection = new SqlConnection(ConnectionString))
        {
            var results = await connection.QueryAsync<User>(
                "[dbo].[User_ReadByPremium]",
                new { Premium = premium },
                commandType: CommandType.StoredProcedure);

            UnprotectData(results);
            return results.ToList();
        }
    }

    public async Task<string?> GetPublicKeyAsync(Guid id)
    {
        using (var connection = new SqlConnection(ConnectionString))
        {
            var results = await connection.QueryAsync<string>(
                $"[{Schema}].[{Table}_ReadPublicKeyById]",
                new { Id = id },
                commandType: CommandType.StoredProcedure);

            return results.SingleOrDefault();
        }
    }

    public async Task<DateTime> GetAccountRevisionDateAsync(Guid id)
    {
        using (var connection = new SqlConnection(ReadOnlyConnectionString))
        {
            var results = await connection.QueryAsync<DateTime>(
                $"[{Schema}].[{Table}_ReadAccountRevisionDateById]",
                new { Id = id },
                commandType: CommandType.StoredProcedure);

            return results.SingleOrDefault();
        }
    }

    public override async Task<User> CreateAsync(User user)
    {
        await ProtectDataAndSaveAsync(user, async () => await base.CreateAsync(user));
        return user;
    }

    public override async Task ReplaceAsync(User user)
    {
        await ProtectDataAndSaveAsync(user, async () => await base.ReplaceAsync(user));
    }

    public override async Task DeleteAsync(User user)
    {
        using (var connection = new SqlConnection(ConnectionString))
        {
            await connection.ExecuteAsync(
                $"[{Schema}].[{Table}_DeleteById]",
                new { Id = user.Id },
                commandType: CommandType.StoredProcedure,
                commandTimeout: 180);
        }
    }
    public async Task DeleteManyAsync(IEnumerable<User> users)
    {
        var ids = users.Select(user => user.Id);
        using (var connection = new SqlConnection(ConnectionString))
        {
            await connection.ExecuteAsync(
                $"[{Schema}].[{Table}_DeleteByIds]",
                new { Ids = JsonSerializer.Serialize(ids) },
                commandType: CommandType.StoredProcedure,
                commandTimeout: 180);
        }
    }

    public async Task UpdateStorageAsync(Guid id)
    {
        using (var connection = new SqlConnection(ConnectionString))
        {
            await connection.ExecuteAsync(
                $"[{Schema}].[{Table}_UpdateStorage]",
                new { Id = id },
                commandType: CommandType.StoredProcedure,
                commandTimeout: 180);
        }
    }

    public async Task UpdateRenewalReminderDateAsync(Guid id, DateTime renewalReminderDate)
    {
        using (var connection = new SqlConnection(ConnectionString))
        {
            await connection.ExecuteAsync(
                $"[{Schema}].[User_UpdateRenewalReminderDate]",
                new { Id = id, RenewalReminderDate = renewalReminderDate },
                commandType: CommandType.StoredProcedure);
        }
    }

    /// <inheritdoc />
    public DatabaseTransactionAction UpdateUserKeysV2(User user)
    {
        user.AccountRevisionDate = user.RevisionDate;

        return async (connection, transaction) =>
        {
            await connection.ExecuteAsync(
                $"[{Schema}].[{Table}_Update]",
                WithProtectedFields(user),
                transaction: transaction,
                commandType: CommandType.StoredProcedure);
        };
    }

    /// <inheritdoc />
    public DatabaseTransactionAction SetV2AccountCryptographicState(Guid userId,
        UserAccountKeysData accountKeysData)
    {
        return async (connection, transaction) =>
        {
            var timestamp = DateTime.UtcNow;

            await connection.ExecuteAsync(
                "[dbo].[User_UpdateAccountCryptographicState]",
                new
                {
                    Id = userId,
                    PublicKey = accountKeysData.PublicKeyEncryptionKeyPairData.PublicKey,
                    PrivateKey = accountKeysData.PublicKeyEncryptionKeyPairData.WrappedPrivateKey,
                    SignedPublicKey = accountKeysData.PublicKeyEncryptionKeyPairData.SignedPublicKey,
                    SecurityState = accountKeysData.SecurityStateData!.SecurityState,
                    SecurityVersion = accountKeysData.SecurityStateData!.SecurityVersion,
                    SignatureKeyPairId = CoreHelpers.GenerateComb(),
                    SignatureAlgorithm = accountKeysData.SignatureKeyPairData!.SignatureAlgorithm,
                    SigningKey = accountKeysData.SignatureKeyPairData!.WrappedSigningKey,
                    VerifyingKey = accountKeysData.SignatureKeyPairData!.VerifyingKey,
                    RevisionDate = timestamp,
                    AccountRevisionDate = timestamp
                },
                transaction: transaction,
                commandType: CommandType.StoredProcedure);
        };
    }

    public async Task<IEnumerable<User>> GetManyAsync(IEnumerable<Guid> ids)
    {
        using (var connection = new SqlConnection(ReadOnlyConnectionString))
        {
            var results = await connection.QueryAsync<User>(
                $"[{Schema}].[{Table}_ReadByIds]",
                new { Ids = ids.ToGuidIdArrayTVP() },
                commandType: CommandType.StoredProcedure);

            UnprotectData(results);
            return results.ToList();
        }
    }

    public async Task<IEnumerable<UserWithCalculatedPremium>> GetManyWithCalculatedPremiumAsync(IEnumerable<Guid> ids)
    {
        using (var connection = new SqlConnection(ReadOnlyConnectionString))
        {
            var results = await connection.QueryAsync<UserWithCalculatedPremium>(
                $"[{Schema}].[{Table}_ReadByIdsWithCalculatedPremium]",
                new { Ids = JsonSerializer.Serialize(ids) },
                commandType: CommandType.StoredProcedure);

            UnprotectData(results);
            return results.ToList();
        }
    }

    public async Task<UserWithCalculatedPremium?> GetCalculatedPremiumAsync(Guid userId)
    {
        var result = await GetManyWithCalculatedPremiumAsync([userId]);

        UnprotectData(result);
        return result.SingleOrDefault();
    }

    public async Task<IEnumerable<UserPremiumAccess>> GetPremiumAccessByIdsAsync(IEnumerable<Guid> ids)
    {
        using (var connection = new SqlConnection(ReadOnlyConnectionString))
        {
            var results = await connection.QueryAsync<UserPremiumAccess>(
                $"[{Schema}].[{Table}_ReadPremiumAccessByIds]",
                new { Ids = ids.ToGuidIdArrayTVP() },
                commandType: CommandType.StoredProcedure);

            return results.ToList();
        }
    }

    public async Task<UserPremiumAccess?> GetPremiumAccessAsync(Guid userId)
    {
        var result = await GetPremiumAccessByIdsAsync([userId]);
        return result.SingleOrDefault();
    }

    public DatabaseTransactionAction SetKeyConnectorUserKey(Guid userId, string keyConnectorWrappedUserKey)
    {
        var protectedKeyConnectorWrappedUserKey = string.Concat(Constants.DatabaseFieldProtectedPrefix,
            _dataProtector.Protect(keyConnectorWrappedUserKey));

        return async (connection, transaction) =>
        {
            var timestamp = DateTime.UtcNow;

            await connection.ExecuteAsync(
                "[dbo].[User_UpdateKeyConnectorUserKey]",
                new
                {
                    Id = userId,
                    Key = protectedKeyConnectorWrappedUserKey,
                    // Key Connector does not use KDF, so we set some defaults
                    Kdf = KdfType.Argon2id,
                    KdfIterations = KdfConstants.ARGON2_ITERATIONS.Default,
                    KdfMemory = KdfConstants.ARGON2_MEMORY.Default,
                    KdfParallelism = KdfConstants.ARGON2_PARALLELISM.Default,
                    UsesKeyConnector = true,
                    RevisionDate = timestamp,
                    AccountRevisionDate = timestamp
                },
                transaction: transaction,
                commandType: CommandType.StoredProcedure);
        };
    }

    public DatabaseTransactionAction SetMasterPassword(Guid userId, MasterPasswordUnlockData masterPasswordUnlockData,
        string serverSideHashedMasterPasswordAuthenticationHash, string? masterPasswordHint)
    {
        var protectedMasterKeyWrappedUserKey = string.Concat(Constants.DatabaseFieldProtectedPrefix,
            _dataProtector.Protect(masterPasswordUnlockData.MasterKeyWrappedUserKey));

        var protectedServerSideHashedMasterPasswordAuthenticationHash = string.Concat(
            Constants.DatabaseFieldProtectedPrefix,
            _dataProtector.Protect(serverSideHashedMasterPasswordAuthenticationHash));

        return async (connection, transaction) =>
        {
            var timestamp = DateTime.UtcNow;

            await connection.ExecuteAsync(
                "[dbo].[User_UpdateMasterPassword]",
                new
                {
                    Id = userId,
                    MasterPassword = protectedServerSideHashedMasterPasswordAuthenticationHash,
                    MasterPasswordHint = masterPasswordHint,
                    Key = protectedMasterKeyWrappedUserKey,
                    Kdf = masterPasswordUnlockData.Kdf.KdfType,
                    KdfIterations = masterPasswordUnlockData.Kdf.Iterations,
                    KdfMemory = masterPasswordUnlockData.Kdf.Memory,
                    KdfParallelism = masterPasswordUnlockData.Kdf.Parallelism,
                    RevisionDate = timestamp,
                    AccountRevisionDate = timestamp,
                    MasterPasswordSalt = masterPasswordUnlockData.Salt
                    // TODO (PM-35501): Add SecurityStamp so the rotation done in
                    // MasterPasswordService.BuildUpdateUserDelegateSetInitialMasterPassword
                    // is persisted.
                    // TODO Need to add User.LastPasswordChangeDate here in PM-34905
                },
                transaction: transaction,
                commandType: CommandType.StoredProcedure);
        };
    }

    /// <inheritdoc />
    public DatabaseTransactionAction CreateUser(User user)
    {
        if (user.Id == default)
        {
            throw new ArgumentException("The user must have an assigned id.", nameof(user));
        }

        return async (connection, transaction) =>
        {
            await connection.ExecuteAsync(
                $"[{Schema}].[{Table}_Create]",
                WithProtectedFields(user),
                transaction: transaction,
                commandType: CommandType.StoredProcedure);
        };
    }

    /// <inheritdoc />
    public DatabaseTransactionAction SetUserKeyId(Guid userId, KeyId userKeyId)
    {
        return async (connection, transaction) =>
        {
            await connection.ExecuteAsync(
                "[dbo].[User_SetUserKeyId]",
                new { Id = userId, UserKeyId = userKeyId.ToString(), RevisionDate = DateTime.UtcNow },
                transaction: transaction,
                commandType: CommandType.StoredProcedure);
        };
    }

    private async Task ProtectDataAndSaveAsync(User user, Func<Task> saveTask)
    {
        if (user == null)
        {
            await saveTask();
            return;
        }

        // Capture original values
        var originalMasterPassword = user.MasterPassword;
        var originalKey = user.Key;

        // Protect values
        ProtectData(user);

        // Save
        await saveTask();

        // Restore original values
        user.MasterPassword = originalMasterPassword;
        user.Key = originalKey;
    }

    private void ProtectData(User user)
    {
        if (user.MasterPassword != null)
        {
            user.MasterPassword = ProtectValue(user.MasterPassword);
        }

        if (user.Key != null)
        {
            user.Key = ProtectValue(user.Key);
        }
    }

    private string? ProtectValue(string? value) => DatabaseFieldProtectionHelper.Protect(_dataProtector, value);

    /// <summary>
    /// Builds the stored procedure parameters from every property of <paramref name="user"/>, with the protected
    /// fields replaced by their protected values. The <paramref name="user"/> keeps its plaintext values.
    /// </summary>
    private DynamicParameters WithProtectedFields(User user)
    {
        var parameters = new DynamicParameters(user);
        parameters.Add(nameof(User.MasterPassword), ProtectValue(user.MasterPassword));
        parameters.Add(nameof(User.Key), ProtectValue(user.Key));
        return parameters;
    }

    private void UnprotectData(User? user)
    {
        if (user == null)
        {
            return;
        }

        user.MasterPassword = DatabaseFieldProtectionHelper.Unprotect(_dataProtector, user.MasterPassword);
        user.Key = DatabaseFieldProtectionHelper.Unprotect(_dataProtector, user.Key);
    }

    private void UnprotectData(IEnumerable<User> users)
    {
        if (users == null)
        {
            return;
        }

        foreach (var user in users)
        {
            UnprotectData(user);
        }
    }
}
