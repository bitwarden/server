// FIXME: Update this file to be null safe and then delete the line below
#nullable disable

using Bit.Core.Auth.Repositories;
using Bit.Core.Auth.UserFeatures.UserMasterPassword.Data;
using Bit.Core.Auth.UserFeatures.UserMasterPassword.Interfaces;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.KeyManagement.Exceptions;
using Bit.Core.KeyManagement.Repositories;
using Bit.Core.KeyManagement.UserKey.Models.Data;
using Bit.Core.KeyManagement.Utilities;
using Bit.Core.Platform.Push;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Core.Tools.Repositories;
using Bit.Core.Vault.Repositories;
using Microsoft.AspNetCore.Identity;

namespace Bit.Core.KeyManagement.UserKey.Implementations;

/// <inheritdoc />
public class RotateUserAccountKeysCommand : IRotateUserAccountKeysCommand
{
    private readonly IUserService _userService;
    private readonly IUserRepository _userRepository;
    private readonly ICipherRepository _cipherRepository;
    private readonly IFolderRepository _folderRepository;
    private readonly ISendRepository _sendRepository;
    private readonly IAgentConnectionRepository _agentConnectionRepository;
    private readonly IEmergencyAccessRepository _emergencyAccessRepository;
    private readonly IOrganizationUserRepository _organizationUserRepository;
    private readonly IDeviceRepository _deviceRepository;
    private readonly IPushNotificationService _pushService;
    private readonly IdentityErrorDescriber _identityErrorDescriber;
    private readonly IWebAuthnCredentialRepository _credentialRepository;
    private readonly IMasterPasswordService _masterPasswordService;
    private readonly IUserSignatureKeyPairRepository _userSignatureKeyPairRepository;

    /// <summary>
    /// Instantiates a new <see cref="RotateUserAccountKeysCommand"/>
    /// </summary>
    /// <param name="userService">Master password hash validation</param>
    /// <param name="userRepository">Updates user keys and re-encrypted data if needed</param>
    /// <param name="cipherRepository">Provides a method to update re-encrypted cipher data</param>
    /// <param name="folderRepository">Provides a method to update re-encrypted folder data</param>
    /// <param name="sendRepository">Provides a method to update re-encrypted send data</param>
    /// <param name="emergencyAccessRepository">Provides a method to update re-encrypted emergency access data</param>
    /// <param name="organizationUserRepository">Provides a method to update re-encrypted organization user data</param>
    /// <param name="deviceRepository">Provides a method to update re-encrypted device keys</param>
    /// <param name="masterPasswordService">Applies master password mutations (hash, key, hint, time markers) on the password-change rotation path</param>
    /// <param name="pushService">Logs out user from other devices after successful rotation</param>
    /// <param name="errors">Provides a password mismatch error if master password hash validation fails</param>
    /// <param name="credentialRepository">Provides a method to update re-encrypted WebAuthn keys</param>
    /// <param name="userSignatureKeyPairRepository">Provides a method to update re-encrypted signature keys</param>
    public RotateUserAccountKeysCommand(IUserService userService, IUserRepository userRepository,
        ICipherRepository cipherRepository, IFolderRepository folderRepository, ISendRepository sendRepository,
        IAgentConnectionRepository agentConnectionRepository,
        IEmergencyAccessRepository emergencyAccessRepository, IOrganizationUserRepository organizationUserRepository,
        IDeviceRepository deviceRepository,
        IMasterPasswordService masterPasswordService,
        IPushNotificationService pushService, IdentityErrorDescriber errors, IWebAuthnCredentialRepository credentialRepository,
        IUserSignatureKeyPairRepository userSignatureKeyPairRepository)
    {
        _userService = userService;
        _userRepository = userRepository;
        _cipherRepository = cipherRepository;
        _folderRepository = folderRepository;
        _sendRepository = sendRepository;
        _agentConnectionRepository = agentConnectionRepository;
        _emergencyAccessRepository = emergencyAccessRepository;
        _organizationUserRepository = organizationUserRepository;
        _deviceRepository = deviceRepository;
        _pushService = pushService;
        _identityErrorDescriber = errors;
        _credentialRepository = credentialRepository;
        _masterPasswordService = masterPasswordService;
        _userSignatureKeyPairRepository = userSignatureKeyPairRepository;
    }

    /// <inheritdoc />
    public async Task<IdentityResult> PasswordChangeAndRotateUserAccountKeysAsync(User user, PasswordChangeAndRotateUserAccountKeysData model)
    {
        if (user == null)
        {
            throw new ArgumentNullException(nameof(user));
        }

        if (!await _userService.CheckPasswordAsync(user, model.OldMasterKeyAuthenticationHash))
        {
            return IdentityResult.Failed(_identityErrorDescriber.PasswordMismatch());
        }

        model.ValidateForUser(user);

        List<DatabaseTransactionAction> saveEncryptedDataActions = [];

        // A manual key rotation always logs the user out, so a V2 upgrade token is never needed here.
        // Discard anything the client submitted, which also clears a token left over from an earlier upgrade.
        model.BaseData.V2UpgradeToken = null;
        await BaseRotateUserAccountKeysAsync(model.BaseData, user, saveEncryptedDataActions);

        // Delegate the master password mutation (hash, wrapped user key, hint, time markers) to
        // MasterPasswordService.
        // - RefreshStamp = false: BaseRotateUserAccountKeysAsync already owns SecurityStamp rotation
        //   with V2-upgrade-token-aware logic; the service must not double-handle it.
        // - MasterPasswordHint populated from the request because a password change can update the hint.
        var updatePasswordData = new UpdateExistingPasswordData
        {
            MasterPasswordAuthentication = model.MasterPasswordAuthenticationData,
            MasterPasswordUnlock = model.MasterPasswordUnlockData,
            ValidatePassword = true,
            RefreshStamp = false,
            MasterPasswordHint = model.MasterPasswordHint,
        };
        var preparedResult = await _masterPasswordService.PrepareUpdateExistingMasterPasswordAsync(user, updatePasswordData);
        if (preparedResult.TryPickT1(out var errors, out _))
        {
            return IdentityResult.Failed(errors);
        }

        // Equal timestamps mark a rotation done together with a password change (e.g. for Admin diagnostics).
        user.LastKeyRotationDate = user.LastPasswordChangeDate = DateTime.UtcNow;

        await _userRepository.UpdateUserKeyAndEncryptedDataV2Async(user, saveEncryptedDataActions);

        await HandlePushNotificationAsync(shouldPersistV2UpgradeToken: false, user);
        return IdentityResult.Success;
    }

    /// <inheritdoc />
    public async Task MasterPasswordRotateUserAccountKeysAsync(User user, MasterPasswordRotateUserAccountKeysData model)
    {
        ArgumentNullException.ThrowIfNull(user);

        model.ValidateForUser(user);

        List<DatabaseTransactionAction> saveEncryptedDataActions = [];
        var shouldPersistV2UpgradeToken =
            await BaseRotateUserAccountKeysAsync(model.BaseData, user, saveEncryptedDataActions);
        user.Key = model.MasterPasswordUnlockData.MasterKeyWrappedUserKey;

        await _userRepository.UpdateUserKeyAndEncryptedDataV2Async(user, saveEncryptedDataActions);

        await HandlePushNotificationAsync(shouldPersistV2UpgradeToken, user);
    }

    /// <inheritdoc />
    public async Task TdeRotateUserAccountKeysAsync(User user, TdeRotateUserAccountKeysData model)
    {
        ArgumentNullException.ThrowIfNull(user);

        model.ValidateForUser(user);

        List<DatabaseTransactionAction> saveEncryptedDataActions = [];
        var shouldPersistV2UpgradeToken = await BaseRotateUserAccountKeysAsync(model.BaseData, user, saveEncryptedDataActions);

        await _userRepository.UpdateUserKeyAndEncryptedDataV2Async(user, saveEncryptedDataActions);

        await HandlePushNotificationAsync(shouldPersistV2UpgradeToken, user);
    }

    /// <inheritdoc />
    public async Task KeyConnectorRotateUserAccountKeysAsync(User user, KeyConnectorRotateUserAccountKeysData model)
    {
        ArgumentNullException.ThrowIfNull(user);

        model.ValidateForUser(user);

        List<DatabaseTransactionAction> saveEncryptedDataActions = [];
        var shouldPersistV2UpgradeToken = await BaseRotateUserAccountKeysAsync(model.BaseData, user, saveEncryptedDataActions);
        user.Key = model.KeyConnectorKeyWrappedUserKey;

        await _userRepository.UpdateUserKeyAndEncryptedDataV2Async(user, saveEncryptedDataActions);

        await HandlePushNotificationAsync(shouldPersistV2UpgradeToken, user);
    }

    private async Task RotateV2AccountKeysAsync(BaseRotateUserAccountKeysData model, User user, List<DatabaseTransactionAction> saveEncryptedDataActions)
    {
        ValidateV2Encryption(model);
        await ValidateVerifyingKeyUnchangedAsync(model, user);

        saveEncryptedDataActions.Add(_userSignatureKeyPairRepository.UpdateForKeyRotation(user.Id, model.AccountKeys.SignatureKeyPairData));
        user.SignedPublicKey = model.AccountKeys.PublicKeyEncryptionKeyPairData.SignedPublicKey;
        user.SecurityState = model.AccountKeys.SecurityStateData!.SecurityState;
        user.SecurityVersion = model.AccountKeys.SecurityStateData.SecurityVersion;
    }

    private void UpgradeV1ToV2Keys(BaseRotateUserAccountKeysData model, User user, List<DatabaseTransactionAction> saveEncryptedDataActions)
    {
        ValidateV2Encryption(model);
        saveEncryptedDataActions.Add(_userSignatureKeyPairRepository.SetUserSignatureKeyPair(user.Id, model.AccountKeys.SignatureKeyPairData));
        user.SignedPublicKey = model.AccountKeys.PublicKeyEncryptionKeyPairData.SignedPublicKey;
        user.SecurityState = model.AccountKeys.SecurityStateData!.SecurityState;
        user.SecurityVersion = model.AccountKeys.SecurityStateData.SecurityVersion;
    }

    internal async Task UpdateAccountKeysAsync(BaseRotateUserAccountKeysData model, User user, List<DatabaseTransactionAction> saveEncryptedDataActions)
    {
        ValidatePublicKeyEncryptionKeyPairUnchanged(model, user);

        if (user.HasV2KeyShape())
        {
            await RotateV2AccountKeysAsync(model, user, saveEncryptedDataActions);
        }
        else if (model.AccountKeys.SignatureKeyPairData != null)
        {
            UpgradeV1ToV2Keys(model, user, saveEncryptedDataActions);
        }
        else
        {
            if (EncryptionParsing.GetEncryptionType(model.AccountKeys.PublicKeyEncryptionKeyPairData.WrappedPrivateKey) != EncryptionType.AesCbc256_HmacSha256_B64)
            {
                throw new AccountKeyRotationException(AccountKeyRotationFailureReason.InvalidV1PrivateKeyEncryption,
                    "The provided account private key was not wrapped with AES-256-CBC-HMAC");
            }
            // V1 user to V1 user rotation needs to further changes, the private key was re-encrypted.
        }

        // Private key is re-wrapped with new user key by client
        user.PrivateKey = model.AccountKeys.PublicKeyEncryptionKeyPairData.WrappedPrivateKey;
    }

    internal void UpdateUserData(BaseRotateUserAccountKeysData model, User user, List<DatabaseTransactionAction> saveEncryptedDataActions)
    {
        // The revision date has to be updated so that de-synced clients don't accidentally post over the re-encrypted data
        // with an old-user key-encrypted copy
        var now = DateTime.UtcNow;

        if (model.Ciphers.Any())
        {
            var ciphersWithUpdatedDate = model.Ciphers.ToList().Select(c => { c.RevisionDate = now; return c; });
            saveEncryptedDataActions.Add(_cipherRepository.UpdateForKeyRotation(user.Id, ciphersWithUpdatedDate));
        }

        if (model.Folders.Any())
        {
            var foldersWithUpdatedDate = model.Folders.ToList().Select(f => { f.RevisionDate = now; return f; });
            saveEncryptedDataActions.Add(_folderRepository.UpdateForKeyRotation(user.Id, foldersWithUpdatedDate));
        }

        if (model.Sends.Any())
        {
            var sendsWithUpdatedDate = model.Sends.ToList().Select(s => { s.RevisionDate = now; return s; });
            saveEncryptedDataActions.Add(_sendRepository.UpdateForKeyRotation(user.Id, sendsWithUpdatedDate));
        }

        // Re-wrap agent-access PSKs with the new user key. The API request model + a fail-closed rotation
        // completeness validator (ensuring the client submits every agent connection) must be wired before
        // the OIDC-provider flag is enabled in production, or a rotation could orphan an un-rewrapped PSK.
        if (model.AgentConnections.Any())
        {
            var connectionsWithUpdatedDate = model.AgentConnections.ToList()
                .Select(c => { c.RevisionDate = now; return c; });
            saveEncryptedDataActions.Add(
                _agentConnectionRepository.UpdateForKeyRotation(user.Id, connectionsWithUpdatedDate));
        }
    }

    private async Task ValidateVerifyingKeyUnchangedAsync(BaseRotateUserAccountKeysData model, User user)
    {
        var currentSignatureKeyPair = await _userSignatureKeyPairRepository.GetByUserIdAsync(user.Id)
            ?? throw new AccountKeyRotationDataIntegrityException(
                AccountKeyRotationFailureReason.MissingStoredSignatureKeyPair,
                "User does not have a signature key pair.");
        if (model.AccountKeys.SignatureKeyPairData.VerifyingKey != currentSignatureKeyPair!.VerifyingKey)
        {
            throw new AccountKeyRotationException(AccountKeyRotationFailureReason.VerifyingKeyChanged,
                "The provided verifying key does not match the user's current verifying key.");
        }
    }

    private static void ValidatePublicKeyEncryptionKeyPairUnchanged(BaseRotateUserAccountKeysData model, User user)
    {
        var publicKey = model.AccountKeys.PublicKeyEncryptionKeyPairData.PublicKey;
        if (publicKey != user.PublicKey)
        {
            throw new AccountKeyRotationException(AccountKeyRotationFailureReason.PublicKeyChanged,
                "The provided account public key does not match the user's current public key, and changing the account asymmetric key pair is currently not supported during key rotation.");
        }
    }

    private static void ValidateV2Encryption(BaseRotateUserAccountKeysData model)
    {
        if (model.AccountKeys.SignatureKeyPairData == null)
        {
            throw new AccountKeyRotationException(AccountKeyRotationFailureReason.MissingSignatureKeyPair,
                "Signature key pair data is required for V2 encryption.");
        }
        if (EncryptionParsing.GetEncryptionType(model.AccountKeys.SignatureKeyPairData.WrappedSigningKey) != EncryptionType.CoseEncrypt0B64)
        {
            throw new AccountKeyRotationException(AccountKeyRotationFailureReason.InvalidSigningKeyEncryption,
                "The provided signing key data is not wrapped with XChaCha20-Poly1305.");
        }
        if (string.IsNullOrEmpty(model.AccountKeys.SignatureKeyPairData.VerifyingKey))
        {
            throw new AccountKeyRotationException(AccountKeyRotationFailureReason.MissingVerifyingKey,
                "The provided signature key pair data does not contain a valid verifying key.");
        }

        if (EncryptionParsing.GetEncryptionType(model.AccountKeys.PublicKeyEncryptionKeyPairData.WrappedPrivateKey) != EncryptionType.CoseEncrypt0B64)
        {
            throw new AccountKeyRotationException(AccountKeyRotationFailureReason.InvalidV2PrivateKeyEncryption,
                "The provided private key encryption key is not wrapped with XChaCha20-Poly1305.");
        }
        if (string.IsNullOrEmpty(model.AccountKeys.PublicKeyEncryptionKeyPairData.SignedPublicKey))
        {
            throw new AccountKeyRotationException(AccountKeyRotationFailureReason.MissingSignedPublicKey,
                "No signed public key provided, but the user already has a signature key pair.");
        }
        if (model.AccountKeys.SecurityStateData == null || string.IsNullOrEmpty(model.AccountKeys.SecurityStateData.SecurityState))
        {
            throw new AccountKeyRotationException(AccountKeyRotationFailureReason.MissingSecurityState,
                "No signed security state provider for V2 user");
        }
    }

    private void UpdateBaseUnlockMethods(BaseRotateUserAccountKeysData model, User user, List<DatabaseTransactionAction> saveEncryptedDataActions)
    {
        if (model.EmergencyAccesses.Any())
        {
            saveEncryptedDataActions.Add(_emergencyAccessRepository.UpdateForKeyRotation(user.Id, model.EmergencyAccesses));
        }

        if (model.OrganizationUsers.Any())
        {
            saveEncryptedDataActions.Add(_organizationUserRepository.UpdateForKeyRotation(user.Id, model.OrganizationUsers));
        }

        if (model.WebAuthnKeys.Any())
        {
            saveEncryptedDataActions.Add(_credentialRepository.UpdateKeysForRotationAsync(user.Id, model.WebAuthnKeys));
        }

        if (model.DeviceKeys.Any())
        {
            saveEncryptedDataActions.Add(_deviceRepository.UpdateKeysForRotationAsync(user.Id, model.DeviceKeys));
        }
    }

    private async Task<bool> BaseRotateUserAccountKeysAsync(BaseRotateUserAccountKeysData baseModel, User user,
        List<DatabaseTransactionAction> saveEncryptedDataActions)
    {
        baseModel.ValidateOldUserKeyIdForUser(user);

        var now = DateTime.UtcNow;
        user.RevisionDate = user.AccountRevisionDate = now;
        user.LastKeyRotationDate = now;
        user.SetUserKeyId(baseModel.NewUserKeyId);

        // V2UpgradeToken is only valid for V1 users transitioning to V2.
        // For V2 users the token is semantically invalid — discard it and perform a full logout.
        var shouldPersistV2UpgradeToken = baseModel.V2UpgradeToken != null && !user.HasV2KeyShape();
        if (shouldPersistV2UpgradeToken)
        {
            user.V2UpgradeToken = baseModel.V2UpgradeToken!.ToJson();
        }
        else
        {
            user.V2UpgradeToken = null;
            user.SecurityStamp = Guid.NewGuid().ToString();
        }

        // Each membership enrolled in account recovery gets a copy of the token. Account recovery gives the admin
        // the V1 user key, so the admin can unwrap the V2 user key from the token. The admin then re-wraps the
        // account recovery key with it, and the member sees no prompt. Without an account recovery key the token
        // is of no use.
        foreach (var organizationUser in baseModel.OrganizationUsers)
        {
            organizationUser.V2UpgradeToken = organizationUser.IsEnrolledInAccountRecovery()
                ? user.V2UpgradeToken
                : null;
        }

        await UpdateAccountKeysAsync(baseModel, user, saveEncryptedDataActions);
        UpdateBaseUnlockMethods(baseModel, user, saveEncryptedDataActions);
        UpdateUserData(baseModel, user, saveEncryptedDataActions);
        return shouldPersistV2UpgradeToken;
    }

    private async Task HandlePushNotificationAsync(bool shouldPersistV2UpgradeToken, User user)
    {
        if (shouldPersistV2UpgradeToken)
        {
            await _pushService.PushLogOutAsync(user.Id,
                reason: PushNotificationLogOutReason.KeyRotation);
        }
        else
        {
            await _pushService.PushLogOutAsync(user.Id);
        }
    }
}
