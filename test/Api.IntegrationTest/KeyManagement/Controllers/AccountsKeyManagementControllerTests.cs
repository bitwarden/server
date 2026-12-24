#nullable enable
using System.Net;
using System.Text.Json;
using Bit.Api.IntegrationTest.Factories;
using Bit.Api.IntegrationTest.Helpers;
using Bit.Api.KeyManagement.Models.Requests;
using Bit.Api.KeyManagement.Models.Responses;
using Bit.Api.Tools.Models.Request;
using Bit.Api.Vault.Models.Request;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models.Api.Request.Accounts;
using Bit.Core.Billing.Enums;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.KeyManagement.Entities;
using Bit.Core.KeyManagement.Enums;
using Bit.Core.KeyManagement.Kdf;
using Bit.Core.KeyManagement.Models.Api.Request;
using Bit.Core.KeyManagement.Models.Data;
using Bit.Core.KeyManagement.Repositories;
using Bit.Core.Models;
using Bit.Core.Platform.Push;
using Bit.Core.Repositories;
using Bit.Core.Vault.Enums;
using Bit.Test.Common.AutoFixture.Attributes;
using Bit.Test.Common.Helpers;
using Microsoft.AspNetCore.Identity;
using NSubstitute;
using Xunit;

namespace Bit.Api.IntegrationTest.KeyManagement.Controllers;

public class AccountsKeyManagementControllerTests : IClassFixture<ApiApplicationFactory>, IAsyncLifetime
{
    private static readonly string _mockEncryptedString =
        "2.AOs41Hd8OQiCPXjyJKCiDA==|O6OHgt2U2hJGBSNGnimJmg==|iD33s8B69C8JhYYhSa4V1tArjvLr8eEaGqOV7BRo5Jk=";
    private static readonly string _mockEncryptedType2String2 =
        "2.06CDSJjTZaigYHUuswIq5A==|trxgZl2RCkYrrmCvGE9WNA==|w5p05eI5wsaYeSyWtsAPvBX63vj798kIMxBTfSB0BQg=";
    private static readonly string _mockEncryptedType7String = "7.AOs41Hd8OQiCPXjyJKCiDA==";
    private static readonly string _mockUnsignedSharedKey = "4.06CDSJjTZaigYHUuswIq5A==";
    private static readonly string _mockEncryptedType7String2 = "7.Mi1iaXR3YXJkZW4tZGF0YQo=";
    private static readonly string _mockEncryptedType7WrappedSigningKey = "7.DRv74Kg1RSlFSam1MNFlGD==";
    private const string _mockKeyId = "0123456789abcdef0123456789abcdef";
    private const string _mockOldKeyId = "fedcba9876543210fedcba9876543210";

    private readonly HttpClient _client;
    private readonly IEmergencyAccessRepository _emergencyAccessRepository;
    private readonly IOrganizationUserRepository _organizationUserRepository;
    private readonly ApiApplicationFactory _factory;
    private readonly LoginHelper _loginHelper;
    private readonly IUserRepository _userRepository;
    private readonly IDeviceRepository _deviceRepository;
    private readonly IPasswordHasher<User> _passwordHasher;
    private readonly IOrganizationRepository _organizationRepository;
    private readonly IUserSignatureKeyPairRepository _userSignatureKeyPairRepository;
    private readonly IPushNotificationService _pushNotificationService;
    private string _ownerEmail = null!;

    public AccountsKeyManagementControllerTests(ApiApplicationFactory factory)
    {
        _factory = factory;
        _factory.SubstituteService<IPushNotificationService>(_ => { });
        _client = factory.CreateClient();
        _loginHelper = new LoginHelper(_factory, _client);
        _userRepository = _factory.GetService<IUserRepository>();
        _deviceRepository = _factory.GetService<IDeviceRepository>();
        _emergencyAccessRepository = _factory.GetService<IEmergencyAccessRepository>();
        _organizationUserRepository = _factory.GetService<IOrganizationUserRepository>();
        _passwordHasher = _factory.GetService<IPasswordHasher<User>>();
        _organizationRepository = _factory.GetService<IOrganizationRepository>();
        _userSignatureKeyPairRepository = _factory.GetService<IUserSignatureKeyPairRepository>();
        _pushNotificationService = _factory.GetService<IPushNotificationService>();
    }

    public async Task InitializeAsync()
    {
        _ownerEmail = $"integration-test{Guid.NewGuid()}@bitwarden.com";
        await _factory.LoginWithNewAccount(_ownerEmail);
    }

    public Task DisposeAsync()
    {
        _client.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task PostUserKeyIdAsync_NotLoggedIn_Unauthorized()
    {
        var response = await _client.PostAsJsonAsync("/accounts/key-management/user-key-id",
            new SetUserKeyIdRequestModel { UserKeyId = _mockKeyId });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task PostUserKeyIdAsync_MalformedKeyId_BadRequest()
    {
        await _loginHelper.LoginAsync(_ownerEmail);

        var response = await _client.PostAsJsonAsync("/accounts/key-management/user-key-id",
            new { UserKeyId = "not-a-key-id" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task PostUserKeyIdAsync_NoKeyIdRecorded_BackfillsThenRejectsASecondAttempt()
    {
        await _loginHelper.LoginAsync(_ownerEmail);
        var user = await _userRepository.GetByEmailAsync(_ownerEmail);
        Assert.NotNull(user);
        Assert.Null(user.GetUserKeyId());

        var response = await _client.PostAsJsonAsync("/accounts/key-management/user-key-id",
            new SetUserKeyIdRequestModel { UserKeyId = _mockKeyId });
        await Assert.SuccessResponseAsync(response);

        var updatedUser = await _userRepository.GetByEmailAsync(_ownerEmail);
        Assert.NotNull(updatedUser);
        Assert.Equal(_mockKeyId, updatedUser.UserKeyId);

        // Reporting a key id must not be able to rename the key the account is now known to use.
        var secondResponse = await _client.PostAsJsonAsync("/accounts/key-management/user-key-id",
            new SetUserKeyIdRequestModel { UserKeyId = "fedcba9876543210fedcba9876543210" });

        Assert.Equal(HttpStatusCode.BadRequest, secondResponse.StatusCode);

        var unchangedUser = await _userRepository.GetByEmailAsync(_ownerEmail);
        Assert.NotNull(unchangedUser);
        Assert.Equal(_mockKeyId, unchangedUser.UserKeyId);
    }

    [Theory]
    [BitAutoData]
    public async Task RegenerateKeysAsync_NotLoggedIn_Unauthorized(KeyRegenerationRequestModel request)
    {
        request.UserKeyEncryptedUserPrivateKey = _mockEncryptedString;

        var response = await _client.PostAsJsonAsync("/accounts/key-management/regenerate-keys", request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [BitAutoData]
    public async Task RegenerateKeysAsync_WithConfirmedOrgUser_TransitionsToAccepted(
        KeyRegenerationRequestModel request)
    {
        var orgUser = await CreateOrganizationUserAsync(OrganizationUserStatusType.Confirmed);
        await _loginHelper.LoginAsync(_ownerEmail);
        request.UserKeyEncryptedUserPrivateKey = _mockEncryptedString;

        var response = await _client.PostAsJsonAsync("/accounts/key-management/regenerate-keys", request);
        await Assert.SuccessResponseAsync(response);

        var updatedOrgUser = await _organizationUserRepository.GetByIdAsync(orgUser.Id);
        Assert.NotNull(updatedOrgUser);
        Assert.Equal(OrganizationUserStatusType.Accepted, updatedOrgUser.Status);
        Assert.Null(updatedOrgUser.Key);
    }

    [Theory]
    [BitAutoData]
    public async Task RegenerateKeysAsync_WithRevokedOrgUser_DeletesOrgUser(
        KeyRegenerationRequestModel request)
    {
        var orgUser = await CreateOrganizationUserAsync(OrganizationUserStatusType.Revoked);
        await _loginHelper.LoginAsync(_ownerEmail);
        request.UserKeyEncryptedUserPrivateKey = _mockEncryptedString;

        var response = await _client.PostAsJsonAsync("/accounts/key-management/regenerate-keys", request);
        await Assert.SuccessResponseAsync(response);

        var deletedOrgUser = await _organizationUserRepository.GetByIdAsync(orgUser.Id);
        Assert.Null(deletedOrgUser);
    }

    [Theory]
    [BitAutoData(OrganizationUserStatusType.Invited)]
    [BitAutoData(OrganizationUserStatusType.Accepted)]
    public async Task RegenerateKeysAsync_WithInvitedOrAcceptedOrgUser_NoChange(
        OrganizationUserStatusType orgUserStatus,
        KeyRegenerationRequestModel request)
    {
        var orgUser = await CreateOrganizationUserAsync(orgUserStatus);
        await _loginHelper.LoginAsync(_ownerEmail);
        request.UserKeyEncryptedUserPrivateKey = _mockEncryptedString;

        var response = await _client.PostAsJsonAsync("/accounts/key-management/regenerate-keys", request);
        await Assert.SuccessResponseAsync(response);

        var updatedOrgUser = await _organizationUserRepository.GetByIdAsync(orgUser.Id);
        Assert.NotNull(updatedOrgUser);
        Assert.Equal(orgUserStatus, updatedOrgUser.Status);
    }

    [Theory]
    [BitAutoData(EmergencyAccessStatusType.Confirmed)]
    [BitAutoData(EmergencyAccessStatusType.RecoveryInitiated)]
    [BitAutoData(EmergencyAccessStatusType.RecoveryApproved)]
    public async Task RegenerateKeysAsync_WithDesignatedEmergencyAccess_TransitionsToAccepted(
        EmergencyAccessStatusType emergencyAccessStatus,
        KeyRegenerationRequestModel request)
    {
        var ea = await CreateDesignatedEmergencyAccessAsync(emergencyAccessStatus);
        await _loginHelper.LoginAsync(_ownerEmail);
        request.UserKeyEncryptedUserPrivateKey = _mockEncryptedString;

        var response = await _client.PostAsJsonAsync("/accounts/key-management/regenerate-keys", request);
        await Assert.SuccessResponseAsync(response);

        var updatedEa = await _emergencyAccessRepository.GetByIdAsync(ea.Id);
        Assert.NotNull(updatedEa);
        Assert.Equal(EmergencyAccessStatusType.Accepted, updatedEa.Status);
        Assert.Null(updatedEa.KeyEncrypted);
    }

    [Theory]
    [BitAutoData(EmergencyAccessStatusType.Invited)]
    [BitAutoData(EmergencyAccessStatusType.Accepted)]
    public async Task RegenerateKeysAsync_WithInvitedOrAcceptedEmergencyAccess_NoChange(
        EmergencyAccessStatusType emergencyAccessStatus,
        KeyRegenerationRequestModel request)
    {
        var ea = await CreateDesignatedEmergencyAccessAsync(emergencyAccessStatus);
        await _loginHelper.LoginAsync(_ownerEmail);
        request.UserKeyEncryptedUserPrivateKey = _mockEncryptedString;

        var response = await _client.PostAsJsonAsync("/accounts/key-management/regenerate-keys", request);
        await Assert.SuccessResponseAsync(response);

        var updatedEa = await _emergencyAccessRepository.GetByIdAsync(ea.Id);
        Assert.NotNull(updatedEa);
        Assert.Equal(emergencyAccessStatus, updatedEa.Status);
    }

    [Theory]
    [BitAutoData]
    public async Task RegenerateKeysAsync_Success(KeyRegenerationRequestModel request)
    {
        await _loginHelper.LoginAsync(_ownerEmail);
        request.UserKeyEncryptedUserPrivateKey = _mockEncryptedString;

        var response = await _client.PostAsJsonAsync("/accounts/key-management/regenerate-keys", request);
        await Assert.SuccessResponseAsync(response);

        var user = await _userRepository.GetByEmailAsync(_ownerEmail);
        Assert.NotNull(user);
        Assert.Equal(request.UserPublicKey, user.PublicKey);
        Assert.Equal(request.UserKeyEncryptedUserPrivateKey, user.PrivateKey);
    }

    private async Task<OrganizationUser> CreateOrganizationUserAsync(OrganizationUserStatusType organizationUserStatus)
    {
        var (_, organizationUser) = await OrganizationTestHelpers.SignUpAsync(_factory,
            PlanType.EnterpriseAnnually, _ownerEmail, passwordManagerSeats: 10,
            paymentMethod: PaymentMethodType.Card);
        organizationUser.Status = organizationUserStatus;
        await _organizationUserRepository.ReplaceAsync(organizationUser);
        return organizationUser;
    }

    private async Task<EmergencyAccess> CreateDesignatedEmergencyAccessAsync(EmergencyAccessStatusType emergencyAccessStatus)
    {
        var tempEmail = $"integration-test{Guid.NewGuid()}@bitwarden.com";
        await _factory.LoginWithNewAccount(tempEmail);

        var tempUser = await _userRepository.GetByEmailAsync(tempEmail);
        var user = await _userRepository.GetByEmailAsync(_ownerEmail);
        var emergencyAccess = new EmergencyAccess
        {
            GrantorId = tempUser!.Id,
            GranteeId = user!.Id,
            KeyEncrypted = _mockEncryptedString,
            Status = emergencyAccessStatus,
            Type = EmergencyAccessType.View,
            WaitTimeDays = 10,
            CreationDate = DateTime.UtcNow,
            RevisionDate = DateTime.UtcNow
        };
        await _emergencyAccessRepository.CreateAsync(emergencyAccess);
        return emergencyAccess;
    }

    [Theory]
    [BitAutoData]
    public async Task PasswordChangeAndRotateUserAccountKeysAsync_NotLoggedIn_Unauthorized(
        RotateUserAccountKeysAndDataRequestModel request)
    {
        var response = await _client.PostAsJsonAsync("/accounts/key-management/rotate-user-account-keys", request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [BitAutoData]
    public async Task PasswordChangeAndRotateUserAccountKeysAsync_Success(RotateUserAccountKeysAndDataRequestModel request)
    {
        var user = await SetupUserForKeyRotationAsync();
        SetupRotateUserAccountUnlockData(request, user);
        SetupRotateUserAccountData(request);
        SetupRotateUserAccountKeys(request, isV2Crypto: false);
        var originalMasterPassword = user.MasterPassword;

        var response = await _client.PostAsJsonAsync("/accounts/key-management/rotate-user-account-keys", request);
        var responseMessage = await response.Content.ReadAsStringAsync();
        await Assert.SuccessResponseAsync(response);

        var userNewState = await _userRepository.GetByEmailAsync(_ownerEmail);
        Assert.NotNull(userNewState);
        Assert.Equal(request.AccountUnlockData.MasterPasswordUnlockData.Email, userNewState.Email);
        Assert.Equal(request.AccountUnlockData.MasterPasswordUnlockData.KdfType, userNewState.Kdf);
        Assert.Equal(request.AccountUnlockData.MasterPasswordUnlockData.KdfIterations, userNewState.KdfIterations);
        Assert.Equal(request.AccountUnlockData.MasterPasswordUnlockData.KdfMemory, userNewState.KdfMemory);
        Assert.Equal(request.AccountUnlockData.MasterPasswordUnlockData.KdfParallelism, userNewState.KdfParallelism);

        // Parity preservation: master-key-wrapped user key and hint are applied from the request
        Assert.Equal(request.AccountUnlockData.MasterPasswordUnlockData.MasterKeyEncryptedUserKey, userNewState.Key);
        Assert.Equal(request.AccountUnlockData.MasterPasswordUnlockData.MasterPasswordHint, userNewState.MasterPasswordHint);

        // Parity preservation: master password hash is rewritten and verifies against the new authentication hash
        Assert.NotEqual(originalMasterPassword, userNewState.MasterPassword);
        Assert.Equal(
            PasswordVerificationResult.Success,
            _passwordHasher.VerifyHashedPassword(
                userNewState,
                userNewState.MasterPassword!,
                request.AccountUnlockData.MasterPasswordUnlockData.MasterKeyAuthenticationHash));

        // PM-38811 parity gap closer: LastPasswordChangeDate is set on this path via MasterPasswordService
        Assert.NotNull(userNewState.LastPasswordChangeDate);
        Assert.Equal(DateTime.UtcNow, userNewState.LastPasswordChangeDate.Value, TimeSpan.FromMinutes(1));
    }

    [Theory]
    [BitAutoData]
    public async Task PostSetKeyConnectorKeyAsync_NotLoggedIn_Unauthorized(SetKeyConnectorKeyRequestModel request)
    {
        var response = await _client.PostAsJsonAsync("/accounts/set-key-connector-key", request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [BitAutoData]
    public async Task PostSetKeyConnectorKeyAsync_Success(string organizationSsoIdentifier)
    {
        var (ssoUserEmail, organization) = await SetupKeyConnectorTestAsync(OrganizationUserStatusType.Invited, organizationSsoIdentifier);

        var ssoUser = await _userRepository.GetByEmailAsync(ssoUserEmail);
        Assert.NotNull(ssoUser);

        var request = new SetKeyConnectorKeyRequestModel
        {
            Key = _mockEncryptedString,
            Keys = new KeysRequestModel { PublicKey = ssoUser.PublicKey, EncryptedPrivateKey = ssoUser.PrivateKey },
            Kdf = KdfType.PBKDF2_SHA256,
            KdfIterations = KdfConstants.PBKDF2_ITERATIONS.Default,
            OrgIdentifier = organizationSsoIdentifier
        };

        var response = await _client.PostAsJsonAsync("/accounts/set-key-connector-key", request);
        await Assert.SuccessResponseAsync(response);

        var user = await _userRepository.GetByEmailAsync(ssoUserEmail);
        Assert.NotNull(user);
        Assert.Equal(request.Key, user.Key);
        Assert.True(user.UsesKeyConnector);
        Assert.Equal(DateTime.UtcNow, user.RevisionDate, TimeSpan.FromMinutes(1));
        Assert.Equal(DateTime.UtcNow, user.AccountRevisionDate, TimeSpan.FromMinutes(1));
        var ssoOrganizationUser = await _organizationUserRepository.GetByOrganizationAsync(organization.Id, user.Id);
        Assert.NotNull(ssoOrganizationUser);
        Assert.Equal(OrganizationUserStatusType.Accepted, ssoOrganizationUser.Status);
        Assert.Equal(user.Id, ssoOrganizationUser.UserId);
        Assert.Null(ssoOrganizationUser.Email);
    }

    [Fact]
    public async Task PostSetKeyConnectorKeyAsync_V2_NotLoggedIn_Unauthorized()
    {
        var request = new SetKeyConnectorKeyRequestModel
        {
            KeyConnectorKeyWrappedUserKey = _mockEncryptedString,
            AccountKeys = new AccountKeysRequestModel
            {
                AccountPublicKey = "publicKey",
                UserKeyEncryptedAccountPrivateKey = _mockEncryptedType7String
            },
            OrgIdentifier = "test-org"
        };

        var response = await _client.PostAsJsonAsync("/accounts/set-key-connector-key", request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [BitAutoData]
    public async Task PostSetKeyConnectorKeyAsync_V2_Success(string organizationSsoIdentifier)
    {
        var (ssoUserEmail, organization) = await SetupKeyConnectorTestAsync(OrganizationUserStatusType.Invited, organizationSsoIdentifier);

        var request = new SetKeyConnectorKeyRequestModel
        {
            KeyConnectorKeyWrappedUserKey = _mockEncryptedString,
            AccountKeys = new AccountKeysRequestModel
            {
                AccountPublicKey = "publicKey",
                UserKeyEncryptedAccountPrivateKey = _mockEncryptedType7String,
                PublicKeyEncryptionKeyPair = new PublicKeyEncryptionKeyPairRequestModel
                {
                    PublicKey = "publicKey",
                    WrappedPrivateKey = _mockEncryptedType7String,
                    SignedPublicKey = "signedPublicKey"
                },
                SignatureKeyPair = new SignatureKeyPairRequestModel
                {
                    SignatureAlgorithm = "ed25519",
                    WrappedSigningKey = _mockEncryptedType7WrappedSigningKey,
                    VerifyingKey = "verifyingKey"
                },
                SecurityState = new SecurityStateModel
                {
                    SecurityVersion = 2,
                    SecurityState = "v2"
                }
            },
            OrgIdentifier = organizationSsoIdentifier
        };

        var response = await _client.PostAsJsonAsync("/accounts/set-key-connector-key", request);
        await Assert.SuccessResponseAsync(response);

        var user = await _userRepository.GetByEmailAsync(ssoUserEmail);
        Assert.NotNull(user);
        Assert.Equal(request.KeyConnectorKeyWrappedUserKey, user.Key);
        Assert.True(user.UsesKeyConnector);
        Assert.Equal(KdfType.Argon2id, user.Kdf);
        Assert.Equal(KdfConstants.ARGON2_ITERATIONS.Default, user.KdfIterations);
        Assert.Equal(KdfConstants.ARGON2_MEMORY.Default, user.KdfMemory);
        Assert.Equal(KdfConstants.ARGON2_PARALLELISM.Default, user.KdfParallelism);
        Assert.Equal(request.AccountKeys.PublicKeyEncryptionKeyPair!.SignedPublicKey, user.SignedPublicKey);
        Assert.Equal(request.AccountKeys.SecurityState!.SecurityState, user.SecurityState);
        Assert.Equal(request.AccountKeys.SecurityState.SecurityVersion, user.SecurityVersion);
        Assert.Equal(DateTime.UtcNow, user.RevisionDate, TimeSpan.FromMinutes(1));
        Assert.Equal(DateTime.UtcNow, user.AccountRevisionDate, TimeSpan.FromMinutes(1));

        var ssoOrganizationUser =
            await _organizationUserRepository.GetByOrganizationAsync(organization.Id, user.Id);
        Assert.NotNull(ssoOrganizationUser);
        Assert.Equal(OrganizationUserStatusType.Accepted, ssoOrganizationUser.Status);
        Assert.Equal(user.Id, ssoOrganizationUser.UserId);
        Assert.Null(ssoOrganizationUser.Email);

        var signatureKeyPair = await _userSignatureKeyPairRepository.GetByUserIdAsync(user.Id);
        Assert.NotNull(signatureKeyPair);
        Assert.Equal(SignatureAlgorithm.Ed25519, signatureKeyPair.SignatureAlgorithm);
        Assert.Equal(_mockEncryptedType7WrappedSigningKey, signatureKeyPair.WrappedSigningKey);
        Assert.Equal("verifyingKey", signatureKeyPair.VerifyingKey);
    }

    [Fact]
    public async Task PostConvertToKeyConnectorAsync_NotLoggedIn_Unauthorized()
    {
        var response = await _client.PostAsJsonAsync("/accounts/convert-to-key-connector", new { });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task PostConvertToKeyConnectorAsync_Success()
    {
        var (ssoUserEmail, organization) = await SetupKeyConnectorTestAsync(OrganizationUserStatusType.Accepted);
        await SeedMasterPasswordSaltAndHintAsync(ssoUserEmail);

        var response = await _client.PostAsJsonAsync("/accounts/convert-to-key-connector", new { });
        await Assert.SuccessResponseAsync(response);

        var user = await _userRepository.GetByEmailAsync(ssoUserEmail);
        Assert.NotNull(user);
        Assert.Null(user.MasterPassword);
        Assert.Null(user.MasterPasswordSalt);
        Assert.Null(user.MasterPasswordHint);
        Assert.True(user.UsesKeyConnector);
        Assert.Equal(DateTime.UtcNow, user.RevisionDate, TimeSpan.FromMinutes(1));
        Assert.Equal(DateTime.UtcNow, user.AccountRevisionDate, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task PostEnrollToKeyConnectorAsync_NotLoggedIn_Unauthorized()
    {
        var request = new KeyConnectorEnrollmentRequestModel
        {
            KeyConnectorKeyWrappedUserKey = _mockEncryptedString
        };

        var response = await _client.PostAsJsonAsync("/accounts/key-connector/enroll", request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task PostEnrollToKeyConnectorAsync_KeyConnectorKeyWrappedUserKeyMissing_BadRequest()
    {
        var (ssoUserEmail, _) = await SetupKeyConnectorTestAsync(OrganizationUserStatusType.Accepted);

        var request = new KeyConnectorEnrollmentRequestModel
        {
            KeyConnectorKeyWrappedUserKey = " "
        };

        var response = await _client.PostAsJsonAsync("/accounts/key-connector/enroll", request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var user = await _userRepository.GetByEmailAsync(ssoUserEmail);
        Assert.NotNull(user);
        Assert.False(user.UsesKeyConnector);
    }

    [Fact]
    public async Task PostEnrollToKeyConnectorAsync_Success()
    {
        var (ssoUserEmail, _) = await SetupKeyConnectorTestAsync(OrganizationUserStatusType.Accepted);
        await SeedMasterPasswordSaltAndHintAsync(ssoUserEmail);

        var request = new KeyConnectorEnrollmentRequestModel
        {
            KeyConnectorKeyWrappedUserKey = _mockEncryptedString
        };

        var response = await _client.PostAsJsonAsync("/accounts/key-connector/enroll", request);
        await Assert.SuccessResponseAsync(response);

        var user = await _userRepository.GetByEmailAsync(ssoUserEmail);
        Assert.NotNull(user);
        Assert.Null(user.MasterPassword);
        Assert.Null(user.MasterPasswordSalt);
        Assert.Null(user.MasterPasswordHint);
        Assert.True(user.UsesKeyConnector);
        Assert.Equal(request.KeyConnectorKeyWrappedUserKey, user.Key);
        Assert.Equal(DateTime.UtcNow, user.RevisionDate, TimeSpan.FromMinutes(1));
        Assert.Equal(DateTime.UtcNow, user.AccountRevisionDate, TimeSpan.FromMinutes(1));
    }

    [Theory]
    [BitAutoData]
    public async Task RotateV2UserAccountKeysAsync_Success(RotateUserAccountKeysAndDataRequestModel request)
    {
        var user = await SetupUserForKeyRotationAsync(_mockEncryptedType7String, createSignatureKeyPair: true);
        SetupRotateUserAccountUnlockData(request, user);
        SetupRotateUserAccountData(request);
        SetupRotateUserAccountKeys(request, isV2Crypto: true);

        var response = await _client.PostAsJsonAsync("/accounts/key-management/rotate-user-account-keys", request);
        var responseMessage = await response.Content.ReadAsStringAsync();
        await Assert.SuccessResponseAsync(response);

        var userNewState = await _userRepository.GetByEmailAsync(_ownerEmail);
        Assert.NotNull(userNewState);
        Assert.Equal(request.AccountUnlockData.MasterPasswordUnlockData.Email, userNewState.Email);
        Assert.Equal(request.AccountUnlockData.MasterPasswordUnlockData.KdfType, userNewState.Kdf);
        Assert.Equal(request.AccountUnlockData.MasterPasswordUnlockData.KdfIterations, userNewState.KdfIterations);
        Assert.Equal(request.AccountUnlockData.MasterPasswordUnlockData.KdfMemory, userNewState.KdfMemory);
        Assert.Equal(request.AccountUnlockData.MasterPasswordUnlockData.KdfParallelism, userNewState.KdfParallelism);

        // Assert V2-specific fields
        Assert.Equal(request.AccountKeys.PublicKeyEncryptionKeyPair!.SignedPublicKey, userNewState.SignedPublicKey);
        Assert.Equal(request.AccountKeys.SecurityState!.SecurityState, userNewState.SecurityState);
        Assert.Equal(request.AccountKeys.SecurityState.SecurityVersion, userNewState.SecurityVersion);

        var signatureKeyPair = await _userSignatureKeyPairRepository.GetByUserIdAsync(userNewState.Id);
        Assert.NotNull(signatureKeyPair);
        Assert.Equal(SignatureAlgorithm.Ed25519, signatureKeyPair.SignatureAlgorithm);
        Assert.Equal(request.AccountKeys.SignatureKeyPair!.WrappedSigningKey, signatureKeyPair.WrappedSigningKey);
        Assert.Equal(request.AccountKeys.SignatureKeyPair.VerifyingKey, signatureKeyPair.VerifyingKey);
    }

    [Theory]
    [BitAutoData]
    public async Task RotateUpgradeToV2UserAccountKeysAsync_Success(RotateUserAccountKeysAndDataRequestModel request)
    {
        var user = await SetupUserForKeyRotationAsync();
        SetupRotateUserAccountUnlockData(request, user);
        SetupRotateUserAccountData(request);
        SetupRotateUserAccountKeys(request, isV2Crypto: true);

        var response = await _client.PostAsJsonAsync("/accounts/key-management/rotate-user-account-keys", request);
        var responseMessage = await response.Content.ReadAsStringAsync();
        await Assert.SuccessResponseAsync(response);

        var userNewState = await _userRepository.GetByEmailAsync(_ownerEmail);
        Assert.NotNull(userNewState);
        Assert.Equal(request.AccountUnlockData.MasterPasswordUnlockData.Email, userNewState.Email);
        Assert.Equal(request.AccountUnlockData.MasterPasswordUnlockData.KdfType, userNewState.Kdf);
        Assert.Equal(request.AccountUnlockData.MasterPasswordUnlockData.KdfIterations, userNewState.KdfIterations);
        Assert.Equal(request.AccountUnlockData.MasterPasswordUnlockData.KdfMemory, userNewState.KdfMemory);
        Assert.Equal(request.AccountUnlockData.MasterPasswordUnlockData.KdfParallelism, userNewState.KdfParallelism);

        // Assert V2 upgrade-specific fields
        Assert.Equal(request.AccountKeys.PublicKeyEncryptionKeyPair!.SignedPublicKey, userNewState.SignedPublicKey);
        Assert.Equal(request.AccountKeys.SecurityState!.SecurityState, userNewState.SecurityState);
        Assert.Equal(request.AccountKeys.SecurityState.SecurityVersion, userNewState.SecurityVersion);

        var signatureKeyPair = await _userSignatureKeyPairRepository.GetByUserIdAsync(userNewState.Id);
        Assert.NotNull(signatureKeyPair);
        Assert.Equal(SignatureAlgorithm.Ed25519, signatureKeyPair.SignatureAlgorithm);
        Assert.Equal(request.AccountKeys.SignatureKeyPair!.WrappedSigningKey, signatureKeyPair.WrappedSigningKey);
        Assert.Equal(request.AccountKeys.SignatureKeyPair.VerifyingKey, signatureKeyPair.VerifyingKey);
    }

    [Theory]
    [BitAutoData]
    public async Task RotateUserAccountKeys_V1Crypto_WithV2UpgradeToken_IgnoresToken_AndLogsOut(
        RotateUserAccountKeysAndDataRequestModel request)
    {
        var user = await SetupUserForKeyRotationAsync();
        SetupRotateUserAccountUnlockData(request, user);
        SetupRotateUserAccountData(request);
        SetupRotateUserAccountKeys(request, isV2Crypto: false);
        request.AccountUnlockData.V2UpgradeToken = new V2UpgradeTokenRequestModel
        {
            WrappedUserKey1 = _mockEncryptedType7String,
            WrappedUserKey2 = _mockEncryptedString
        };

        var response = await _client.PostAsJsonAsync("/accounts/key-management/rotate-user-account-keys", request);
        await Assert.SuccessResponseAsync(response);

        var userNewState = await _userRepository.GetByEmailAsync(_ownerEmail);
        Assert.NotNull(userNewState);

        // A manual rotation always logs out, so the submitted token is ignored
        Assert.Null(userNewState.V2UpgradeToken);

        // Security stamp must change (logout occurred)
        Assert.NotEqual(user.SecurityStamp, userNewState.SecurityStamp);

        // Standard logout push sent without a reason (full logout, not KeyRotation)
        await _pushNotificationService.Received(1)
            .PushAsync(Arg.Is<PushNotification<LogOutPushNotification>>(n => n.Type == PushType.LogOut && n.TargetId == userNewState.Id));
    }

    [Theory]
    [BitAutoData]
    public async Task RotateUserAccountKeys_V2Crypto_WithV2UpgradeToken_IgnoresToken_AndLogsOut(
        RotateUserAccountKeysAndDataRequestModel request)
    {
        var user = await SetupUserForKeyRotationAsync(_mockEncryptedType7String, createSignatureKeyPair: true);
        SetupRotateUserAccountUnlockData(request, user);
        SetupRotateUserAccountData(request);
        SetupRotateUserAccountKeys(request, isV2Crypto: true);
        request.AccountUnlockData.V2UpgradeToken = new V2UpgradeTokenRequestModel
        {
            WrappedUserKey1 = _mockEncryptedType7String,
            WrappedUserKey2 = _mockEncryptedString
        };

        var response = await _client.PostAsJsonAsync("/accounts/key-management/rotate-user-account-keys", request);
        await Assert.SuccessResponseAsync(response);

        var userNewState = await _userRepository.GetByEmailAsync(_ownerEmail);
        Assert.NotNull(userNewState);

        // Token must NOT be stored (V2 users don't need upgrade token)
        Assert.Null(userNewState.V2UpgradeToken);

        // Security stamp must change (logout occurred)
        Assert.NotEqual(user.SecurityStamp, userNewState.SecurityStamp);

        // Standard logout push sent without a reason (full logout, not KeyRotation)
        await _pushNotificationService.Received(1)
            .PushAsync(Arg.Is<PushNotification<LogOutPushNotification>>(n => n.Type == PushType.LogOut && n.TargetId == userNewState.Id && n.Payload.Reason == null));
    }

    [Theory]
    [BitAutoData]
    public async Task RotateUserAccountKeys_WithoutV2UpgradeToken_DoesNotSetToken_AndLogsOut(
        RotateUserAccountKeysAndDataRequestModel request)
    {
        var user = await SetupUserForKeyRotationAsync();
        SetupRotateUserAccountUnlockData(request, user);
        SetupRotateUserAccountData(request);
        SetupRotateUserAccountKeys(request, isV2Crypto: false);

        var response = await _client.PostAsJsonAsync("/accounts/key-management/rotate-user-account-keys", request);
        await Assert.SuccessResponseAsync(response);

        var userNewState = await _userRepository.GetByEmailAsync(_ownerEmail);
        Assert.NotNull(userNewState);
        Assert.Null(userNewState.V2UpgradeToken);
        Assert.NotEqual(user.SecurityStamp, userNewState.SecurityStamp);
        await _pushNotificationService.Received(1).PushAsync(Arg.Is<PushNotification<LogOutPushNotification>>(n => n.Type == PushType.LogOut && n.TargetId == userNewState.Id && n.Payload.Reason == null));
    }

    [Theory]
    [BitAutoData]
    public async Task RotateUserAccountKeys_WithExistingV2UpgradeToken_WithoutNewToken_ClearsStaleToken_AndLogsOut(
        RotateUserAccountKeysAndDataRequestModel request)
    {
        // Arrange
        var user = await SetupUserForKeyRotationAsync();

        // Add existing stale token to user BEFORE rotation
        var staleToken = new V2UpgradeTokenData
        {
            WrappedUserKey1 = _mockEncryptedType7String,
            WrappedUserKey2 = _mockEncryptedString
        };
        user.V2UpgradeToken = staleToken.ToJson();
        await _userRepository.ReplaceAsync(user);

        // Setup request WITHOUT V2UpgradeToken
        SetupRotateUserAccountUnlockData(request, user);
        SetupRotateUserAccountData(request);
        SetupRotateUserAccountKeys(request, isV2Crypto: false);
        request.AccountUnlockData.V2UpgradeToken = null; // Explicit: No new token

        // Act
        var response = await _client.PostAsJsonAsync("/accounts/key-management/rotate-user-account-keys", request);
        await Assert.SuccessResponseAsync(response);

        // Assert
        var userNewState = await _userRepository.GetByEmailAsync(_ownerEmail);
        Assert.NotNull(userNewState);

        // Critical: Verify stale token is cleared
        Assert.Null(userNewState.V2UpgradeToken);

        // Verify logout behavior (SecurityStamp should be different)
        Assert.NotEqual(user.SecurityStamp, userNewState.SecurityStamp);
        await _pushNotificationService.Received(1).PushAsync(Arg.Is<PushNotification<LogOutPushNotification>>(n => n.Type == PushType.LogOut && n.TargetId == userNewState.Id && n.Payload.Reason == null));
    }

    [Theory]
    [BitAutoData]
    public async Task RotateUserAccountKeys_WithExistingV2UpgradeToken_WithNewToken_ClearsToken_AndLogsOut(
        RotateUserAccountKeysAndDataRequestModel request)
    {
        // Arrange
        var user = await SetupUserForKeyRotationAsync();

        // Add existing old token to user BEFORE rotation
        user.V2UpgradeToken = new V2UpgradeTokenData
        {
            WrappedUserKey1 = _mockEncryptedType7String2,
            WrappedUserKey2 = _mockEncryptedType2String2
        }.ToJson();
        await _userRepository.ReplaceAsync(user);

        // Setup request WITH new V2UpgradeToken
        SetupRotateUserAccountUnlockData(request, user);
        SetupRotateUserAccountData(request);
        SetupRotateUserAccountKeys(request, isV2Crypto: false);
        request.AccountUnlockData.V2UpgradeToken = new V2UpgradeTokenRequestModel
        {
            WrappedUserKey1 = _mockEncryptedType7String,
            WrappedUserKey2 = _mockEncryptedString
        };

        // Act
        var response = await _client.PostAsJsonAsync("/accounts/key-management/rotate-user-account-keys", request);
        await Assert.SuccessResponseAsync(response);

        // Assert
        var userNewState = await _userRepository.GetByEmailAsync(_ownerEmail);
        Assert.NotNull(userNewState);

        // Neither the old nor the new token survives a manual rotation
        Assert.Null(userNewState.V2UpgradeToken);

        // Security stamp must change (logout occurred)
        Assert.NotEqual(user.SecurityStamp, userNewState.SecurityStamp);

        // Standard logout push sent without a reason (full logout, not KeyRotation)
        await _pushNotificationService.Received(1)
            .PushAsync(Arg.Is<PushNotification<LogOutPushNotification>>(n => n.Type == PushType.LogOut && n.TargetId == userNewState.Id));
    }

    [Theory]
    [BitAutoData]
    public async Task RotateUserAccountKeys_V2Crypto_WithExistingV2UpgradeToken_WithoutNewToken_ClearsStaleToken_AndLogsOut(
        RotateUserAccountKeysAndDataRequestModel request)
    {
        // Arrange
        var user = await SetupUserForKeyRotationAsync(_mockEncryptedType7String, createSignatureKeyPair: true);

        // Add existing stale token to V2 crypto user BEFORE rotation
        var staleToken = new V2UpgradeTokenData
        {
            WrappedUserKey1 = _mockEncryptedType7String,
            WrappedUserKey2 = _mockEncryptedString
        };
        user.V2UpgradeToken = staleToken.ToJson();
        await _userRepository.ReplaceAsync(user);

        // Setup request WITHOUT V2UpgradeToken
        SetupRotateUserAccountUnlockData(request, user);
        SetupRotateUserAccountData(request);
        SetupRotateUserAccountKeys(request, isV2Crypto: true);
        request.AccountUnlockData.V2UpgradeToken = null; // Explicit: No new token

        // Act
        var response = await _client.PostAsJsonAsync("/accounts/key-management/rotate-user-account-keys", request);
        await Assert.SuccessResponseAsync(response);

        // Assert
        var userNewState = await _userRepository.GetByEmailAsync(_ownerEmail);
        Assert.NotNull(userNewState);

        // Critical: Verify stale token is cleared for V2 crypto users
        Assert.Null(userNewState.V2UpgradeToken);

        // Verify logout behavior (SecurityStamp should be different)
        Assert.NotEqual(user.SecurityStamp, userNewState.SecurityStamp);
        await _pushNotificationService.Received(1).PushAsync(Arg.Is<PushNotification<LogOutPushNotification>>(n => n.Type == PushType.LogOut && n.TargetId == userNewState.Id && n.Payload.Reason == null));
    }

    [Fact]
    public async Task GetKeyConnectorConfirmationDetailsAsync_Success()
    {
        var (ssoUserEmail, organization) = await SetupKeyConnectorTestAsync(OrganizationUserStatusType.Invited);

        await OrganizationTestHelpers.CreateUserAsync(_factory, organization.Id, ssoUserEmail,
            OrganizationUserType.User, userStatusType: OrganizationUserStatusType.Accepted);

        var response = await _client.GetAsync($"/accounts/key-connector/confirmation-details/{organization.Identifier}");
        await Assert.SuccessResponseAsync(response);
        var result = await response.Content.ReadFromJsonAsync<KeyConnectorConfirmationDetailsResponseModel>();

        Assert.NotNull(result);
        Assert.Equal(organization.Name, result.OrganizationName);
    }

    [Theory]
    [BitAutoData]
    public async Task RotateUserKeysAsync_NotLoggedIn_Unauthorized(
        RotateUserKeysRequestModel request)
    {
        var response = await _client.PostAsJsonAsync("/accounts/key-management/rotate-user-keys", request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [BitAutoData]
    public async Task RotateUserKeysAsync_V2Rotation_Success(RotateUserKeysRequestModel request)
    {
        var user = await SetupUserForKeyRotationAsync(_mockEncryptedType7String, true);
        SetupMasterPasswordRotateUserAccount(request, user);

        var response = await _client.PostAsJsonAsync("/accounts/key-management/rotate-user-keys", request);
        await Assert.SuccessResponseAsync(response);

        var userNewState = await _userRepository.GetByEmailAsync(_ownerEmail);
        Assert.NotNull(userNewState);
        Assert.Equal(request.UnlockMethodData.MasterPasswordUnlockData!.MasterKeyWrappedUserKey, userNewState.Key);
        Assert.Equal(request.WrappedAccountCryptographicState.PublicKeyEncryptionKeyPair.SignedPublicKey,
            userNewState.SignedPublicKey);
        Assert.Equal(request.WrappedAccountCryptographicState.SecurityState.SecurityState, userNewState.SecurityState);
        Assert.Equal(request.WrappedAccountCryptographicState.SecurityState.SecurityVersion,
            userNewState.SecurityVersion);

        var signatureKeyPair = await _userSignatureKeyPairRepository.GetByUserIdAsync(userNewState.Id);
        Assert.NotNull(signatureKeyPair);
        Assert.Equal(SignatureAlgorithm.Ed25519, signatureKeyPair.SignatureAlgorithm);
        Assert.Equal(request.WrappedAccountCryptographicState.SignatureKeyPair.WrappedSigningKey,
            signatureKeyPair.WrappedSigningKey);
        Assert.Equal(request.WrappedAccountCryptographicState.SignatureKeyPair.VerifyingKey,
            signatureKeyPair.VerifyingKey);
    }

    [Theory]
    [BitAutoData]
    public async Task RotateUserKeysAsync_V1ToV2Rotation_Success(RotateUserKeysRequestModel request)
    {
        var user = await SetupUserForKeyRotationAsync();
        SetupMasterPasswordRotateUserAccount(request, user, true);

        var response = await _client.PostAsJsonAsync("/accounts/key-management/rotate-user-keys", request);
        await Assert.SuccessResponseAsync(response);

        var userNewState = await _userRepository.GetByEmailAsync(_ownerEmail);
        Assert.NotNull(userNewState);
        Assert.Equal(request.UnlockMethodData.MasterPasswordUnlockData!.MasterKeyWrappedUserKey, userNewState.Key);
        Assert.Equal(request.WrappedAccountCryptographicState.PublicKeyEncryptionKeyPair.SignedPublicKey,
            userNewState.SignedPublicKey);
        Assert.Equal(request.WrappedAccountCryptographicState.SecurityState.SecurityState, userNewState.SecurityState);
        Assert.Equal(request.WrappedAccountCryptographicState.SecurityState.SecurityVersion,
            userNewState.SecurityVersion);
        Assert.NotNull(userNewState.V2UpgradeToken);
        Assert.Contains($"\"WrappedUserKey1\":\"{_mockEncryptedType7String}\"", userNewState.V2UpgradeToken);
        Assert.Contains($"\"WrappedUserKey2\":\"{_mockEncryptedString}\"", userNewState.V2UpgradeToken);

        var signatureKeyPair = await _userSignatureKeyPairRepository.GetByUserIdAsync(userNewState.Id);
        Assert.NotNull(signatureKeyPair);
        Assert.Equal(SignatureAlgorithm.Ed25519, signatureKeyPair.SignatureAlgorithm);
        Assert.Equal(request.WrappedAccountCryptographicState.SignatureKeyPair.WrappedSigningKey,
            signatureKeyPair.WrappedSigningKey);
        Assert.Equal(request.WrappedAccountCryptographicState.SignatureKeyPair.VerifyingKey,
            signatureKeyPair.VerifyingKey);
    }

    [Theory]
    [BitAutoData]
    public async Task RotateUserKeysAsync_V1ToV2Rotation_OrganizationUserEnrolledInAccountRecovery_SetsTokenAndKeepsAccountRecoveryKey(
        RotateUserKeysRequestModel request)
    {
        // Arrange
        var (organization, organizationUser) = await OrganizationTestHelpers.SignUpAsync(_factory,
            PlanType.EnterpriseAnnually, _ownerEmail, passwordManagerSeats: 10,
            paymentMethod: PaymentMethodType.Card);
        var user = await SetupUserForKeyRotationAsync();

        organizationUser.ResetPasswordKey = _mockEncryptedString;
        await _organizationUserRepository.ReplaceAsync(organizationUser);

        // An upgrade rotation cannot re-encapsulate the account recovery key, so the client sends none
        SetupMasterPasswordRotateUserAccount(request, user, upgradeToken: true);
        request.UnlockData.OrganizationAccountRecoveryUnlockData =
        [
            new OrganizationUserAccountRecoveryRequestModel
            {
                OrganizationId = organization.Id,
                ResetPasswordKey = null
            }
        ];

        // Act
        var response = await _client.PostAsJsonAsync("/accounts/key-management/rotate-user-keys", request);
        await Assert.SuccessResponseAsync(response);

        // Assert - The admin reaches the same token through the membership
        var userNewState = await _userRepository.GetByEmailAsync(_ownerEmail);
        Assert.NotNull(userNewState);
        Assert.NotNull(userNewState.V2UpgradeToken);

        var membership = await _organizationUserRepository.GetByIdAsync(organizationUser.Id);
        Assert.NotNull(membership);
        Assert.Equal(userNewState.V2UpgradeToken, membership.V2UpgradeToken);

        // The stored key survives, so the organization keeps account recovery for this member
        Assert.Equal(_mockEncryptedString, membership.ResetPasswordKey);
    }

    [Theory]
    [BitAutoData]
    public async Task RotateUserKeysAsync_V1ToV2Rotation_WithAccountRecoveryKey_UnprocessableEntity(
        RotateUserKeysRequestModel request)
    {
        // Arrange
        var (organization, organizationUser) = await OrganizationTestHelpers.SignUpAsync(_factory,
            PlanType.EnterpriseAnnually, _ownerEmail, passwordManagerSeats: 10,
            paymentMethod: PaymentMethodType.Card);
        var user = await SetupUserForKeyRotationAsync();

        organizationUser.ResetPasswordKey = _mockEncryptedString;
        await _organizationUserRepository.ReplaceAsync(organizationUser);

        SetupMasterPasswordRotateUserAccount(request, user, upgradeToken: true);
        request.UnlockData.OrganizationAccountRecoveryUnlockData =
        [
            new OrganizationUserAccountRecoveryRequestModel
            {
                OrganizationId = organization.Id,
                ResetPasswordKey = _mockUnsignedSharedKey
            }
        ];

        // Act
        var response = await _client.PostAsJsonAsync("/accounts/key-management/rotate-user-keys", request);

        // Assert - Sending a key during an upgrade is a client bug, so the whole rotation is refused
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);

        var membership = await _organizationUserRepository.GetByIdAsync(organizationUser.Id);
        Assert.NotNull(membership);
        Assert.Equal(_mockEncryptedString, membership.ResetPasswordKey);
    }

    [Theory]
    [BitAutoData]
    public async Task RotateUserKeysAsync_V1ToV2Rotation_OrganizationUserNotEnrolledInAccountRecovery_DoesNotSetTokenOnMembership(
        RotateUserKeysRequestModel request)
    {
        // Arrange - The member is not enrolled in account recovery, so the row has no account recovery key
        var (_, organizationUser) = await OrganizationTestHelpers.SignUpAsync(_factory,
            PlanType.EnterpriseAnnually, _ownerEmail, passwordManagerSeats: 10,
            paymentMethod: PaymentMethodType.Card);
        var user = await SetupUserForKeyRotationAsync();

        SetupMasterPasswordRotateUserAccount(request, user, upgradeToken: true);

        // Act
        var response = await _client.PostAsJsonAsync("/accounts/key-management/rotate-user-keys", request);
        await Assert.SuccessResponseAsync(response);

        // Assert - The user keeps the token, but the membership does not get a copy
        var userNewState = await _userRepository.GetByEmailAsync(_ownerEmail);
        Assert.NotNull(userNewState);
        Assert.NotNull(userNewState.V2UpgradeToken);

        var membership = await _organizationUserRepository.GetByIdAsync(organizationUser.Id);
        Assert.NotNull(membership);
        Assert.Null(membership.V2UpgradeToken);
    }

    [Theory]
    [BitAutoData]
    public async Task RotateUserKeysAsync_MasterPasswordUnlockDataKeyIdDoesNotMatchNewUserKeyId_UnprocessableEntity(
        RotateUserKeysRequestModel request)
    {
        var user = await SetupUserForKeyRotationAsync(_mockEncryptedType7String, true);
        SetupMasterPasswordRotateUserAccount(request, user);
        request.NewUserKeyId = "fedcba9876543210fedcba9876543210";

        var response = await _client.PostAsJsonAsync("/accounts/key-management/rotate-user-keys", request);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Theory]
    [BitAutoData]
    public async Task RotateUserKeysAsync_MasterPasswordUnlockDataKeyIdWithoutNewUserKeyId_UnprocessableEntity(
        RotateUserKeysRequestModel request)
    {
        var user = await SetupUserForKeyRotationAsync(_mockEncryptedType7String, true);
        SetupMasterPasswordRotateUserAccount(request, user);
        request.NewUserKeyId = null;

        var response = await _client.PostAsJsonAsync("/accounts/key-management/rotate-user-keys", request);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Theory]
    [BitAutoData]
    public async Task RotateUserKeysAsync_OldUserKeyIdDoesNotMatchStoredKeyId_Conflict(
        RotateUserKeysRequestModel request)
    {
        var user = await SetupUserForKeyRotationAsync(_mockEncryptedType7String, true);
        SetupMasterPasswordRotateUserAccount(request, user);
        request.OldUserKeyId = "00112233445566778899aabbccddeeff";

        var response = await _client.PostAsJsonAsync("/accounts/key-management/rotate-user-keys", request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var userNewState = await _userRepository.GetByEmailAsync(_ownerEmail);
        Assert.NotNull(userNewState);
        Assert.Equal(user.Key, userNewState.Key);
        Assert.Equal(_mockOldKeyId, userNewState.UserKeyId);
    }

    [Theory]
    [BitAutoData]
    public async Task RotateUserKeysAsync_MalformedOldUserKeyId_BadRequest(RotateUserKeysRequestModel request)
    {
        var user = await SetupUserForKeyRotationAsync(_mockEncryptedType7String, true);
        SetupMasterPasswordRotateUserAccount(request, user);
        request.OldUserKeyId = "not-a-key-id";

        var response = await _client.PostAsJsonAsync("/accounts/key-management/rotate-user-keys", request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [BitAutoData]
    public async Task PasswordChangeAndRotateUserAccountKeysAsync_OldUserKeyIdDoesNotMatchStoredKeyId_Conflict(
        RotateUserAccountKeysAndDataRequestModel request)
    {
        var user = await SetupUserForKeyRotationAsync();
        SetupRotateUserAccountUnlockData(request, user);
        SetupRotateUserAccountData(request);
        SetupRotateUserAccountKeys(request, isV2Crypto: false);
        request.OldUserKeyId = "00112233445566778899aabbccddeeff";

        var response = await _client.PostAsJsonAsync("/accounts/key-management/rotate-user-account-keys", request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var userNewState = await _userRepository.GetByEmailAsync(_ownerEmail);
        Assert.NotNull(userNewState);
        Assert.Equal(user.Key, userNewState.Key);
        Assert.Equal(user.MasterPassword, userNewState.MasterPassword);
        Assert.Equal(_mockOldKeyId, userNewState.UserKeyId);
    }

    [Theory]
    [BitAutoData]
    public async Task RotateUserKeysAsync_WithoutOldUserKeyId_RecordsTheNewUserKeyId(
        RotateUserKeysRequestModel request)
    {
        var user = await SetupUserForKeyRotationAsync(_mockEncryptedType7String, true);
        SetupMasterPasswordRotateUserAccount(request, user);
        // A client that predates the field sends no old key id; it is accepted until the field is required.
        request.OldUserKeyId = null;

        var response = await _client.PostAsJsonAsync("/accounts/key-management/rotate-user-keys", request);
        await Assert.SuccessResponseAsync(response);

        var userNewState = await _userRepository.GetByEmailAsync(_ownerEmail);
        Assert.NotNull(userNewState);
        Assert.Equal(_mockKeyId, userNewState.UserKeyId);
    }

    [Theory]
    [BitAutoData]
    public async Task RotateUserKeysAsync_NoStoredUserKeyId_RecordsTheNewUserKeyId(
        RotateUserKeysRequestModel request)
    {
        var user = await SetupUserForKeyRotationAsync(_mockEncryptedType7String, true);
        // An account that has not reported its key id yet has nothing to compare the old key id against.
        user.SetUserKeyId(null);
        await _userRepository.ReplaceAsync(user);
        SetupMasterPasswordRotateUserAccount(request, user);

        var response = await _client.PostAsJsonAsync("/accounts/key-management/rotate-user-keys", request);
        await Assert.SuccessResponseAsync(response);

        var userNewState = await _userRepository.GetByEmailAsync(_ownerEmail);
        Assert.NotNull(userNewState);
        Assert.Equal(_mockKeyId, userNewState.UserKeyId);
    }

    [Theory]
    [BitAutoData]
    public async Task PasswordChangeAndRotateUserAccountKeysAsync_WithoutOldUserKeyId_RecordsTheNewUserKeyId(
        RotateUserAccountKeysAndDataRequestModel request)
    {
        var user = await SetupUserForKeyRotationAsync();
        SetupRotateUserAccountUnlockData(request, user);
        SetupRotateUserAccountData(request);
        SetupRotateUserAccountKeys(request, isV2Crypto: false);
        // A client that predates the field sends no old key id; it is accepted until the field is required.
        request.OldUserKeyId = null;

        var response = await _client.PostAsJsonAsync("/accounts/key-management/rotate-user-account-keys", request);
        await Assert.SuccessResponseAsync(response);

        var userNewState = await _userRepository.GetByEmailAsync(_ownerEmail);
        Assert.NotNull(userNewState);
        Assert.Equal(_mockKeyId, userNewState.UserKeyId);
    }

    [Theory]
    [BitAutoData]
    public async Task PasswordChangeAndRotateUserAccountKeysAsync_NoStoredUserKeyId_RecordsTheNewUserKeyId(
        RotateUserAccountKeysAndDataRequestModel request)
    {
        var user = await SetupUserForKeyRotationAsync();
        // An account that has not reported its key id yet has nothing to compare the old key id against.
        user.SetUserKeyId(null);
        await _userRepository.ReplaceAsync(user);
        SetupRotateUserAccountUnlockData(request, user);
        SetupRotateUserAccountData(request);
        SetupRotateUserAccountKeys(request, isV2Crypto: false);

        var response = await _client.PostAsJsonAsync("/accounts/key-management/rotate-user-account-keys", request);
        await Assert.SuccessResponseAsync(response);

        var userNewState = await _userRepository.GetByEmailAsync(_ownerEmail);
        Assert.NotNull(userNewState);
        Assert.Equal(_mockKeyId, userNewState.UserKeyId);
    }

    [Theory]
    [BitAutoData(false)]
    [BitAutoData(true)]
    public async Task RotateUserKeysAsync_TdeUserRotation_Success(bool setupAsV2Encryption, RotateUserKeysRequestModel request)
    {
        var user = await SetupTdeUserForKeyRotationAsync(setupAsV2Encryption);
        SetupTdeRotateUserAccount(request);

        var response = await _client.PostAsJsonAsync("/accounts/key-management/rotate-user-keys", request);
        await Assert.SuccessResponseAsync(response);

        var userNewState = await _userRepository.GetByEmailAsync(user.Email);
        Assert.NotNull(userNewState);
        Assert.Null(userNewState.Key);
        Assert.Equal(request.WrappedAccountCryptographicState.PublicKeyEncryptionKeyPair.SignedPublicKey,
            userNewState.SignedPublicKey);
        Assert.Equal(request.WrappedAccountCryptographicState.SecurityState.SecurityState, userNewState.SecurityState);
        Assert.Equal(request.WrappedAccountCryptographicState.SecurityState.SecurityVersion,
            userNewState.SecurityVersion);
        Assert.Null(userNewState.V2UpgradeToken);
        Assert.NotEqual(user.SecurityStamp, userNewState.SecurityStamp);

        var signatureKeyPair = await _userSignatureKeyPairRepository.GetByUserIdAsync(userNewState.Id);
        Assert.NotNull(signatureKeyPair);
        Assert.Equal(SignatureAlgorithm.Ed25519, signatureKeyPair.SignatureAlgorithm);
        Assert.Equal(request.WrappedAccountCryptographicState.SignatureKeyPair.WrappedSigningKey,
            signatureKeyPair.WrappedSigningKey);
        Assert.Equal(request.WrappedAccountCryptographicState.SignatureKeyPair.VerifyingKey,
            signatureKeyPair.VerifyingKey);

        await _pushNotificationService.Received(1).PushAsync(Arg.Is<PushNotification<LogOutPushNotification>>(n => n.Type == PushType.LogOut && n.TargetId == userNewState.Id && n.Payload.Reason == null));
    }

    [Theory]
    [BitAutoData]
    public async Task RotateUserKeysAsync_KeyConnectorV2Rotation_Success(RotateUserKeysRequestModel request)
    {
        var user = await SetupKeyConnectorUserForKeyRotationAsync(setupAsV2Encryption: true);
        SetupKeyConnectorRotateUserAccount(request);

        var response = await _client.PostAsJsonAsync("/accounts/key-management/rotate-user-keys", request);
        await Assert.SuccessResponseAsync(response);

        var userNewState = await _userRepository.GetByEmailAsync(user.Email);
        Assert.NotNull(userNewState);
        Assert.Equal(request.UnlockMethodData.KeyConnectorKeyWrappedUserKey, userNewState.Key);
        Assert.True(userNewState.UsesKeyConnector);
        Assert.Equal(request.WrappedAccountCryptographicState.PublicKeyEncryptionKeyPair.SignedPublicKey,
            userNewState.SignedPublicKey);
        Assert.Equal(request.WrappedAccountCryptographicState.SecurityState.SecurityState, userNewState.SecurityState);
        Assert.Equal(request.WrappedAccountCryptographicState.SecurityState.SecurityVersion,
            userNewState.SecurityVersion);
        Assert.Null(userNewState.V2UpgradeToken);
        Assert.NotEqual(user.SecurityStamp, userNewState.SecurityStamp);

        var signatureKeyPair = await _userSignatureKeyPairRepository.GetByUserIdAsync(userNewState.Id);
        Assert.NotNull(signatureKeyPair);
        Assert.Equal(SignatureAlgorithm.Ed25519, signatureKeyPair.SignatureAlgorithm);
        Assert.Equal(request.WrappedAccountCryptographicState.SignatureKeyPair.WrappedSigningKey,
            signatureKeyPair.WrappedSigningKey);
        Assert.Equal(request.WrappedAccountCryptographicState.SignatureKeyPair.VerifyingKey,
            signatureKeyPair.VerifyingKey);

        await _pushNotificationService.Received(1).PushAsync(Arg.Is<PushNotification<LogOutPushNotification>>(n => n.Type == PushType.LogOut && n.TargetId == userNewState.Id && n.Payload.Reason == null));
    }

    [Theory]
    [BitAutoData]
    public async Task RotateUserKeysAsync_KeyConnectorV1ToV2Rotation_Success(RotateUserKeysRequestModel request)
    {
        var user = await SetupKeyConnectorUserForKeyRotationAsync(setupAsV2Encryption: false);
        SetupKeyConnectorRotateUserAccount(request, upgradeToken: true);

        var response = await _client.PostAsJsonAsync("/accounts/key-management/rotate-user-keys", request);
        await Assert.SuccessResponseAsync(response);

        var userNewState = await _userRepository.GetByEmailAsync(user.Email);
        Assert.NotNull(userNewState);
        Assert.Equal(request.UnlockMethodData.KeyConnectorKeyWrappedUserKey, userNewState.Key);
        Assert.True(userNewState.UsesKeyConnector);
        Assert.Equal(request.WrappedAccountCryptographicState.PublicKeyEncryptionKeyPair.SignedPublicKey,
            userNewState.SignedPublicKey);
        Assert.Equal(request.WrappedAccountCryptographicState.SecurityState.SecurityState, userNewState.SecurityState);
        Assert.Equal(request.WrappedAccountCryptographicState.SecurityState.SecurityVersion,
            userNewState.SecurityVersion);
        Assert.NotNull(userNewState.V2UpgradeToken);
        Assert.Contains($"\"WrappedUserKey1\":\"{_mockEncryptedType7String}\"", userNewState.V2UpgradeToken);
        Assert.Contains($"\"WrappedUserKey2\":\"{_mockEncryptedString}\"", userNewState.V2UpgradeToken);
        Assert.Equal(user.SecurityStamp, userNewState.SecurityStamp);

        var signatureKeyPair = await _userSignatureKeyPairRepository.GetByUserIdAsync(userNewState.Id);
        Assert.NotNull(signatureKeyPair);
        Assert.Equal(SignatureAlgorithm.Ed25519, signatureKeyPair.SignatureAlgorithm);
        Assert.Equal(request.WrappedAccountCryptographicState.SignatureKeyPair.WrappedSigningKey,
            signatureKeyPair.WrappedSigningKey);
        Assert.Equal(request.WrappedAccountCryptographicState.SignatureKeyPair.VerifyingKey,
            signatureKeyPair.VerifyingKey);

        await _pushNotificationService.Received(1)
            .PushAsync(Arg.Is<PushNotification<LogOutPushNotification>>(n => n.Type == PushType.LogOut && n.TargetId == userNewState.Id && n.Payload.Reason == PushNotificationLogOutReason.KeyRotation));
    }

    private async Task<(string, Organization)> SetupKeyConnectorTestAsync(OrganizationUserStatusType userStatusType,
        string organizationSsoIdentifier = "test-sso-identifier")
    {
        var (organization, _) = await OrganizationTestHelpers.SignUpAsync(_factory,
            PlanType.EnterpriseAnnually, _ownerEmail, passwordManagerSeats: 10,
            paymentMethod: PaymentMethodType.Card);
        organization.UseKeyConnector = true;
        organization.UseSso = true;
        organization.Identifier = organizationSsoIdentifier;
        await _organizationRepository.ReplaceAsync(organization);

        var ssoUserEmail = $"integration-test{Guid.NewGuid()}@bitwarden.com";
        await _factory.LoginWithNewAccount(ssoUserEmail);
        await _loginHelper.LoginAsync(ssoUserEmail);

        if (userStatusType == OrganizationUserStatusType.Invited)
        {
            await OrganizationTestHelpers.CreateSsoJitProvisionedUserAsync(_factory, organization.Id, ssoUserEmail);
        }
        else
        {
            await OrganizationTestHelpers.CreateUserAsync(_factory, organization.Id, ssoUserEmail,
                OrganizationUserType.User, userStatusType: userStatusType);
        }

        return (ssoUserEmail, organization);
    }

    // Registration did not populate MasterPasswordSalt or MasterPasswordHint for V1 users, so
    // tests that need to prove the salt- and hint-clearing behavior of the Key Connector
    // conversion must seed them explicitly.
    private async Task SeedMasterPasswordSaltAndHintAsync(string email)
    {
        var user = await _userRepository.GetByEmailAsync(email);
        Assert.NotNull(user);
        user.MasterPasswordSalt = email;
        user.MasterPasswordHint = "existing-hint";
        await _userRepository.ReplaceAsync(user);

        var reloaded = await _userRepository.GetByEmailAsync(email);
        Assert.NotNull(reloaded);
        Assert.NotNull(reloaded.MasterPasswordSalt);
        Assert.NotNull(reloaded.MasterPasswordHint);
    }

    private async Task<User> SetupUserForKeyRotationAsync(
        string? privateKey = null,
        bool createSignatureKeyPair = false)
    {
        await _loginHelper.LoginAsync(_ownerEmail);
        var user = await _userRepository.GetByEmailAsync(_ownerEmail);
        if (user == null)
        {
            throw new InvalidOperationException("User not found.");
        }

        var password = _passwordHasher.HashPassword(user, "newMasterPassword");
        user.MasterPassword = password;
        user.PublicKey = "publicKey";
        user.PrivateKey = privateKey ?? _mockEncryptedString;
        user.SetUserKeyId(KeyId.FromHexEncodedString(_mockOldKeyId));

        // If creating signature key pair, user should already have V2 signed state
        if (createSignatureKeyPair)
        {
            user.SignedPublicKey = "signedPublicKey";
            user.SecurityState = "v2";
            user.SecurityVersion = 2;
        }

        await _userRepository.ReplaceAsync(user);

        if (createSignatureKeyPair)
        {
            await _userSignatureKeyPairRepository.CreateAsync(new UserSignatureKeyPair
            {
                UserId = user.Id,
                SignatureAlgorithm = SignatureAlgorithm.Ed25519,
                SigningKey = _mockEncryptedType7String,
                VerifyingKey = "verifyingKey",
            });
        }

        return user;
    }

    private void SetupRotateUserAccountUnlockData(
        RotateUserAccountKeysAndDataRequestModel request,
        User user)
    {
        // KDF settings
        request.AccountUnlockData.MasterPasswordUnlockData.KdfType = user.Kdf;
        request.AccountUnlockData.MasterPasswordUnlockData.KdfIterations = user.KdfIterations;
        request.AccountUnlockData.MasterPasswordUnlockData.KdfMemory = user.KdfMemory;
        request.AccountUnlockData.MasterPasswordUnlockData.KdfParallelism = user.KdfParallelism;
        request.AccountUnlockData.MasterPasswordUnlockData.Email = user.Email;
        request.AccountUnlockData.MasterPasswordUnlockData.MasterPasswordSalt = user.GetMasterPasswordSalt();
        request.AccountUnlockData.MasterPasswordUnlockData.MasterKeyEncryptedUserKey = _mockEncryptedString;

        // Key ids; the contained key id must match the key id of the user key being rotated to.
        request.AccountUnlockData.MasterPasswordUnlockData.ContainedKeyId = _mockKeyId;
        request.OldUserKeyId = _mockOldKeyId;
        request.NewUserKeyId = _mockKeyId;

        // Unlock data arrays
        request.AccountUnlockData.PasskeyUnlockData = [];
        request.AccountUnlockData.DeviceKeyUnlockData = [];
        request.AccountUnlockData.EmergencyAccessUnlockData = [];
        request.AccountUnlockData.OrganizationAccountRecoveryUnlockData = [];

        // Authentication hash
        request.OldMasterKeyAuthenticationHash = "newMasterPassword";
    }

    private void SetupRotateUserAccountData(RotateUserAccountKeysAndDataRequestModel request)
    {
        request.AccountData = BuildAccountData();
    }

    private void SetupRotateUserAccountKeys(
        RotateUserAccountKeysAndDataRequestModel request,
        bool isV2Crypto)
    {
        request.AccountKeys.AccountPublicKey = "publicKey";

        if (isV2Crypto)
        {
            // V2 crypto: Type 7 encryption with V2 keys and SecurityState
            request.AccountKeys.UserKeyEncryptedAccountPrivateKey = _mockEncryptedType7String;
            request.AccountKeys.PublicKeyEncryptionKeyPair = BuildPublicKeyEncryptionKeyPair();
            request.AccountKeys.SignatureKeyPair = BuildSignatureKeyPair();
            request.AccountKeys.SecurityState = BuildSecurityState();
        }
        else
        {
            // V1 crypto: Type 2 encryption, no V2 keys
            request.AccountKeys.UserKeyEncryptedAccountPrivateKey = _mockEncryptedString;
            request.AccountKeys.PublicKeyEncryptionKeyPair = null;
            request.AccountKeys.SignatureKeyPair = null;
            request.AccountKeys.SecurityState = null;
        }

        request.AccountUnlockData.V2UpgradeToken = null;
    }

    private static void SetupMasterPasswordRotateUserAccount(RotateUserKeysRequestModel request, User user,
        bool upgradeToken = false)
    {
        request.UnlockMethodData = new UnlockMethodRequestModel
        {
            UnlockMethod = Api.KeyManagement.Enums.UnlockMethod.MasterPassword,
            MasterPasswordUnlockData = new MasterPasswordUnlockDataRequestModel
            {
                Kdf = new KdfRequestModel
                {
                    KdfType = user.Kdf,
                    Iterations = user.KdfIterations,
                    Memory = user.KdfMemory,
                    Parallelism = user.KdfParallelism
                },
                MasterKeyWrappedUserKey = _mockEncryptedType7String,
                Salt = user.Email.ToLowerInvariant().Trim(),
                // Must match the key id of the user key being rotated to, see SetupCommonRotate.
                ContainedKeyId = _mockKeyId
            }
        };
        SetupCommonRotate(request, upgradeToken);
    }

    private static void SetupCommonRotate(RotateUserKeysRequestModel request, bool upgradeToken = false)
    {
        request.OldUserKeyId = _mockOldKeyId;
        request.NewUserKeyId = _mockKeyId;

        if (upgradeToken)
        {
            request.UnlockData.V2UpgradeToken = new V2UpgradeTokenRequestModel
            {
                WrappedUserKey1 = _mockEncryptedType7String,
                WrappedUserKey2 = _mockEncryptedString
            };
        }
        else
        {
            request.UnlockData.V2UpgradeToken = null;
        }

        request.WrappedAccountCryptographicState.PublicKeyEncryptionKeyPair = BuildPublicKeyEncryptionKeyPair();
        request.WrappedAccountCryptographicState.SignatureKeyPair = BuildSignatureKeyPair();
        request.WrappedAccountCryptographicState.SecurityState = BuildSecurityState();

        request.UnlockData.PasskeyUnlockData = [];
        request.UnlockData.DeviceKeyUnlockData = [];
        request.UnlockData.EmergencyAccessUnlockData = [];
        request.UnlockData.OrganizationAccountRecoveryUnlockData = [];

        request.AccountData = BuildAccountData();
    }

    private static AccountDataRequestModel BuildAccountData() => new()
    {
        Ciphers =
        [
            new CipherWithIdRequestModel
            {
                Id = Guid.NewGuid(),
                Type = CipherType.Login,
                Name = _mockEncryptedString,
                Data = JsonSerializer.Serialize(new { Username = _mockEncryptedString, Password = _mockEncryptedString }),
            },
        ],
        Folders = [new FolderWithIdRequestModel { Id = Guid.NewGuid(), Name = _mockEncryptedString }],
        Sends =
        [
            new SendWithIdRequestModel
            {
                Id = Guid.NewGuid(),
                Name = _mockEncryptedString,
                Key = _mockEncryptedString,
                Disabled = false,
                DeletionDate = DateTime.UtcNow.AddDays(1),
            },
        ],
    };

    private static PublicKeyEncryptionKeyPairRequestModel BuildPublicKeyEncryptionKeyPair() => new()
    {
        PublicKey = "publicKey",
        WrappedPrivateKey = _mockEncryptedType7String,
        SignedPublicKey = "signedPublicKey",
    };

    private static SignatureKeyPairRequestModel BuildSignatureKeyPair() => new()
    {
        SignatureAlgorithm = "ed25519",
        WrappedSigningKey = _mockEncryptedType7String,
        VerifyingKey = "verifyingKey",
    };

    private static SecurityStateModel BuildSecurityState() => new()
    {
        SecurityVersion = 2,
        SecurityState = "v2",
    };

    private async Task<User> SetupTdeUserForKeyRotationAsync(bool setupAsV2Encryption)
    {
        var tdeUserEmail = $"integration-test-tde{Guid.NewGuid()}@bitwarden.com";
        await _factory.LoginWithNewAccount(tdeUserEmail);
        await _loginHelper.LoginAsync(tdeUserEmail);

        var user = await _userRepository.GetByEmailAsync(tdeUserEmail)
            ?? throw new InvalidOperationException("TDE user not found.");

        user.Key = null;
        user.MasterPassword = null;
        user.PublicKey = "publicKey";
        user.PrivateKey = _mockEncryptedString;
        user.SetUserKeyId(KeyId.FromHexEncodedString(_mockOldKeyId));
        if (setupAsV2Encryption)
        {
            user.PrivateKey = _mockEncryptedType7String;
            user.SignedPublicKey = "signedPublicKey";
            user.SecurityVersion = 2;
            user.SecurityState = "v2-tde";
        }
        await _userRepository.ReplaceAsync(user);

        if (setupAsV2Encryption)
        {
            await _userSignatureKeyPairRepository.CreateAsync(new UserSignatureKeyPair
            {
                UserId = user.Id,
                SignatureAlgorithm = SignatureAlgorithm.Ed25519,
                SigningKey = _mockEncryptedType7String,
                VerifyingKey = "verifyingKey",
            });
        }

        return user;
    }

    private static void SetupTdeRotateUserAccount(RotateUserKeysRequestModel request)
    {
        request.UnlockMethodData = new UnlockMethodRequestModel
        {
            UnlockMethod = Api.KeyManagement.Enums.UnlockMethod.Tde,
            MasterPasswordUnlockData = null
        };
        SetupCommonRotate(request);
    }

    private async Task<User> SetupKeyConnectorUserForKeyRotationAsync(bool setupAsV2Encryption)
    {
        var kcUserEmail = $"integration-test-kc{Guid.NewGuid()}@bitwarden.com";
        await _factory.LoginWithNewAccount(kcUserEmail);
        await _loginHelper.LoginAsync(kcUserEmail);

        var user = await _userRepository.GetByEmailAsync(kcUserEmail)
            ?? throw new InvalidOperationException("Key connector user not found.");

        user.Key = _mockEncryptedString;
        user.MasterPassword = null;
        user.UsesKeyConnector = true;
        user.PublicKey = "publicKey";
        user.PrivateKey = _mockEncryptedString;
        user.SetUserKeyId(KeyId.FromHexEncodedString(_mockOldKeyId));
        if (setupAsV2Encryption)
        {
            user.PrivateKey = _mockEncryptedType7String;
            user.SignedPublicKey = "signedPublicKey";
            user.SecurityVersion = 2;
            user.SecurityState = "v2-kc";
        }
        await _userRepository.ReplaceAsync(user);

        if (setupAsV2Encryption)
        {
            await _userSignatureKeyPairRepository.CreateAsync(new UserSignatureKeyPair
            {
                UserId = user.Id,
                SignatureAlgorithm = SignatureAlgorithm.Ed25519,
                SigningKey = _mockEncryptedType7String,
                VerifyingKey = "verifyingKey",
            });
        }

        return user;
    }

    private static void SetupKeyConnectorRotateUserAccount(RotateUserKeysRequestModel request,
        bool upgradeToken = false)
    {
        request.UnlockMethodData = new UnlockMethodRequestModel
        {
            UnlockMethod = Api.KeyManagement.Enums.UnlockMethod.KeyConnector,
            MasterPasswordUnlockData = null,
            KeyConnectorKeyWrappedUserKey = _mockEncryptedType7String
        };
        SetupCommonRotate(request, upgradeToken);
    }

    [Fact]
    public async Task GetKeyRotationDataAsync_NotLoggedIn_Unauthorized()
    {
        var response = await _client.GetAsync("/accounts/key-management/key-rotation-data");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GetKeyRotationDataAsync_NoData_ReturnsEmptyCollections()
    {
        await _loginHelper.LoginAsync(_ownerEmail);

        var response = await _client.GetAsync("/accounts/key-management/key-rotation-data");
        await Assert.SuccessResponseAsync(response);

        var result = await response.Content.ReadFromJsonAsync<KeyRotationDataResponseModel>();

        Assert.NotNull(result);
        Assert.Empty(result.OrganizationPasswordResetKeyData);
        Assert.Empty(result.EmergencyAccessKeyData);
        Assert.Empty(result.TrustedDeviceKeyData);
        Assert.Empty(result.PasskeyKeyData);
    }

    [Fact]
    public async Task GetKeyRotationDataAsync_WithTrustedDeviceAndGrantedEmergencyAccess_ReturnsFilteredData()
    {
        var grantee = await CreateGrantedEmergencyAccessAsync(EmergencyAccessStatusType.Confirmed);
        await CreateTrustedDeviceAsync();

        await _loginHelper.LoginAsync(_ownerEmail);

        var response = await _client.GetAsync("/accounts/key-management/key-rotation-data");
        await Assert.SuccessResponseAsync(response);

        var result = await response.Content.ReadFromJsonAsync<KeyRotationDataResponseModel>();

        Assert.NotNull(result);

        var emergencyAccess = Assert.Single(result.EmergencyAccessKeyData);
        Assert.Equal(grantee.Id, emergencyAccess.GranteeId);
        Assert.Equal(grantee.PublicKey, emergencyAccess.PublicKey);

        var device = Assert.Single(result.TrustedDeviceKeyData);
        Assert.Equal(_mockEncryptedString, device.EncryptedUserKey);
    }

    private async Task<User> CreateGrantedEmergencyAccessAsync(EmergencyAccessStatusType emergencyAccessStatus)
    {
        var granteeEmail = $"integration-test{Guid.NewGuid()}@bitwarden.com";
        await _factory.LoginWithNewAccount(granteeEmail);

        var grantee = await _userRepository.GetByEmailAsync(granteeEmail);
        var grantor = await _userRepository.GetByEmailAsync(_ownerEmail);
        await _emergencyAccessRepository.CreateAsync(new EmergencyAccess
        {
            GrantorId = grantor!.Id,
            GranteeId = grantee!.Id,
            KeyEncrypted = _mockEncryptedString,
            Status = emergencyAccessStatus,
            Type = EmergencyAccessType.View,
            WaitTimeDays = 10,
            CreationDate = DateTime.UtcNow,
            RevisionDate = DateTime.UtcNow
        });

        return grantee;
    }

    private async Task CreateTrustedDeviceAsync()
    {
        var owner = await _userRepository.GetByEmailAsync(_ownerEmail);
        await _deviceRepository.CreateAsync(new Device
        {
            UserId = owner!.Id,
            Name = "test-device",
            Type = DeviceType.ChromeBrowser,
            Identifier = Guid.NewGuid().ToString(),
            EncryptedUserKey = _mockEncryptedString,
            EncryptedPublicKey = _mockEncryptedString,
            EncryptedPrivateKey = _mockEncryptedString,
        });
    }
}
