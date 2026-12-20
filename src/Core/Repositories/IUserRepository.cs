using Bit.Core.Billing.Premium.Models;
using Bit.Core.Entities;
using Bit.Core.KeyManagement.Models.Data;
using Bit.Core.Models.Data;

namespace Bit.Core.Repositories;

public interface IUserRepository : IRepository<User, Guid>
{
    Task<User?> GetByGatewayCustomerIdAsync(string gatewayCustomerId);
    Task<User?> GetByGatewaySubscriptionIdAsync(string gatewaySubscriptionId);
    Task<User?> GetByEmailAsync(string email);
    Task<IEnumerable<User>> GetManyByEmailsAsync(IEnumerable<string> emails);
    Task<User?> GetBySsoUserAsync(string externalId, Guid? organizationId);
    Task<UserKdfInformation?> GetKdfInformationByEmailAsync(string email);
    Task<ICollection<User>> SearchAsync(string email, int skip, int take);
    Task<ICollection<User>> GetManyByPremiumAsync(bool premium);
    Task<string?> GetPublicKeyAsync(Guid id);
    Task<DateTime> GetAccountRevisionDateAsync(Guid id);
    Task UpdateStorageAsync(Guid id);
    Task UpdateRenewalReminderDateAsync(Guid id, DateTime renewalReminderDate);
    Task<IEnumerable<User>> GetManyAsync(IEnumerable<Guid> ids);
    /// <summary>
    /// Retrieves the data for the requested user IDs and includes an additional property indicating
    /// whether the user has premium access directly or through an organization.
    /// </summary>
    [Obsolete("Use GetPremiumAccessByIdsAsync instead. This method will be removed in a future version.")]
    Task<IEnumerable<UserWithCalculatedPremium>> GetManyWithCalculatedPremiumAsync(IEnumerable<Guid> ids);
    /// <summary>
    /// Retrieves the data for the requested user ID and includes additional property indicating
    /// whether the user has premium access directly or through an organization.
    ///
    /// Calls the same stored procedure as GetManyWithCalculatedPremiumAsync but handles the query
    /// for a single user.
    /// </summary>
    /// <param name="userId">The user ID to retrieve data for.</param>
    /// <returns>User data with calculated premium access; null if nothing is found</returns>
    [Obsolete("Use GetPremiumAccessAsync instead. This method will be removed in a future version.")]
    Task<UserWithCalculatedPremium?> GetCalculatedPremiumAsync(Guid userId);
    /// <summary>
    /// Retrieves premium access status for multiple users.
    /// For internal use - consumers should use IHasPremiumAccessQuery instead.
    /// </summary>
    /// <param name="ids">The user IDs to check</param>
    /// <returns>Collection of UserPremiumAccess objects containing premium status information</returns>
    Task<IEnumerable<UserPremiumAccess>> GetPremiumAccessByIdsAsync(IEnumerable<Guid> ids);
    /// <summary>
    /// Retrieves premium access status for a single user.
    /// For internal use - consumers should use IHasPremiumAccessQuery instead.
    /// </summary>
    /// <param name="userId">The user ID to check</param>
    /// <returns>UserPremiumAccess object containing premium status information, or null if user not found</returns>
    Task<UserPremiumAccess?> GetPremiumAccessAsync(Guid userId);
    /// <summary>
    /// Writes the user row of <paramref name="user"/> for a key rotation: keys, unlock data and account
    /// cryptographic state.
    /// <para>
    /// Warning: run it in one transaction with the actions that write all user key encrypted data. Any user key
    /// encrypted data not included will be lost.
    /// </para>
    /// </summary>
    DatabaseTransactionAction UpdateUserKeysV2(User user);
    /// <summary>
    /// Sets the V2 account cryptographic state of a user: the public key encryption key pair, the security state and
    /// the signature key pair. The caller validates that <paramref name="accountKeysData"/> is a V2 encryption state.
    /// </summary>
    DatabaseTransactionAction SetV2AccountCryptographicState(Guid userId, UserAccountKeysData accountKeysData);
    Task DeleteManyAsync(IEnumerable<User> users);

    /// <summary>
    /// Creates the user row, with every column the <paramref name="user"/> carries.
    /// <para>The caller assigns <see cref="User.Id"/> before building the action.</para>
    /// </summary>
    /// <param name="user">The user to create.</param>
    DatabaseTransactionAction CreateUser(User user);

    DatabaseTransactionAction SetKeyConnectorUserKey(Guid userId, string keyConnectorWrappedUserKey);

    /// <summary>
    /// Sets the master password and KDF for a user.
    /// </summary>
    /// <param name="userId">The user identifier.</param>
    /// <param name="masterPasswordUnlockData">Data for unlocking with the master password.</param>
    /// <param name="serverSideHashedMasterPasswordAuthenticationHash">Server side hash of the user master authentication password hash</param>
    /// <param name="masterPasswordHint">Optional hint for the master password.</param>
    /// <returns>A task to complete the operation.</returns>
    DatabaseTransactionAction SetMasterPassword(Guid userId, MasterPasswordUnlockData masterPasswordUnlockData,
        string serverSideHashedMasterPasswordAuthenticationHash, string? masterPasswordHint);

    /// <summary>
    /// Sets the user key id for a user, overwriting any existing value.
    /// <para>
    /// For flows that establish the user key itself, where the supplied key id is authoritative.
    /// </para>
    /// </summary>
    /// <param name="userId">The user identifier.</param>
    /// <param name="userKeyId">Key id of the user key being established.</param>
    DatabaseTransactionAction SetUserKeyId(Guid userId, KeyId userKeyId);
}
