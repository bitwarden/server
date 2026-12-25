using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.GetOrganizationUserForUser;
using Bit.Core.Auth.Models.Data;
using Bit.Core.Auth.UserFeatures.UserMasterPassword;
using Bit.Core.Auth.UserFeatures.UserMasterPassword.Data;
using Bit.Core.Auth.UserFeatures.UserMasterPassword.Interfaces;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.KeyManagement.Models.Data;
using Bit.Core.OrganizationFeatures.OrganizationUsers.Interfaces;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Core.Test.AutoFixture.OrganizationUserFixtures;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using NSubstitute.ReturnsExtensions;
using Xunit;

namespace Bit.Core.Test.Auth.UserFeatures.UserMasterPassword;

[SutProviderCustomize]
public class FinishSsoJitProvisionMasterPasswordCommandTests
{
    [Theory]
    [BitAutoData]
    public async Task FinishProvisionAsync_Success(SutProvider<FinishSsoJitProvisionMasterPasswordCommand> sutProvider,
        User user, UserAccountKeysData accountKeys, KdfSettings kdfSettings,
        Organization org, [OrganizationUser(OrganizationUserStatusType.Invited)] OrganizationUser orgUser,
        string masterPasswordHint)
    {
        // Arrange
        user.Key = null;
        user.PublicKey = null;
        user.PrivateKey = null;
        var model = CreateValidModel(user, accountKeys, kdfSettings, org.Identifier, masterPasswordHint);

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByIdentifierAsync(org.Identifier)
            .Returns(org);

        sutProvider.GetDependency<IGetOrganizationUserForUserQuery>()
            .GetAsync(org.Id, user)
            .Returns(orgUser);

        DatabaseTransactionAction setAccountKeys = (connection, transaction) => Task.CompletedTask;
        sutProvider.GetDependency<IUserRepository>()
            .SetV2AccountCryptographicState(user.Id, model.AccountKeys!)
            .Returns(setAccountKeys);

        DatabaseTransactionAction mockUpdateUserData = (connection, transaction) => Task.CompletedTask;
        sutProvider.GetDependency<IMasterPasswordService>()
            .BuildUpdateUserDelegateSetInitialMasterPassword(user, Arg.Any<SetInitialPasswordData>())
            .Returns(mockUpdateUserData);

        // Act
        await sutProvider.Sut.FinishProvisionAsync(user, model);

        // Assert
        await sutProvider.GetDependency<IUserRepository>().Received(1)
            .ExecuteInTransactionAsync(Arg.Is<IEnumerable<DatabaseTransactionAction>>(actions =>
                actions.SequenceEqual(new[] { setAccountKeys, mockUpdateUserData })));

        await sutProvider.GetDependency<IEventService>().Received(1)
            .LogUserEventAsync(user.Id, EventType.User_ChangedPassword);

        await sutProvider.GetDependency<IAcceptOrgUserCommand>().Received(1)
            .AcceptOrgUserAsync(orgUser, user, sutProvider.GetDependency<IUserService>());
    }

    [Theory]
    [BitAutoData]
    public async Task FinishProvisionAsync_UserAlreadyHasPassword_ThrowsBadRequestException(
        SutProvider<FinishSsoJitProvisionMasterPasswordCommand> sutProvider,
        User user, UserAccountKeysData accountKeys, KdfSettings kdfSettings, string orgSsoIdentifier, string masterPasswordHint)
    {
        // Arrange
        user.Key = "existing-key";
        var model = CreateValidModel(user, accountKeys, kdfSettings, orgSsoIdentifier, masterPasswordHint);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(
            async () => await sutProvider.Sut.FinishProvisionAsync(user, model));
        Assert.Equal("User already has a master password set.", exception.Message);
    }

    [Theory]
    [BitAutoData(true, false)]
    [BitAutoData(false, true)]
    [BitAutoData(true, true)]
    public async Task FinishProvisionAsync_AccountKeysAlreadyInitialized_ThrowsBadRequestException(
        bool hasPublicKey, bool hasPrivateKey,
        SutProvider<FinishSsoJitProvisionMasterPasswordCommand> sutProvider,
        User user, UserAccountKeysData accountKeys, KdfSettings kdfSettings, string orgSsoIdentifier, string masterPasswordHint)
    {
        // Arrange - e.g. a TDE user: keypair set, no master password.
        user.Key = null;
        user.PublicKey = hasPublicKey ? "existingPublicKey" : null;
        user.PrivateKey = hasPrivateKey ? "existingPrivateKey" : null;
        var model = CreateValidModel(user, accountKeys, kdfSettings, orgSsoIdentifier, masterPasswordHint);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(
            async () => await sutProvider.Sut.FinishProvisionAsync(user, model));
        Assert.Equal("User account keys are already initialized.", exception.Message);
        await sutProvider.GetDependency<IUserRepository>().DidNotReceiveWithAnyArgs()
            .ExecuteInTransactionAsync(default!);
    }

    [Theory]
    [BitAutoData]
    public async Task FinishProvisionAsync_AccountKeysNull_ThrowsBadRequestException(
        SutProvider<FinishSsoJitProvisionMasterPasswordCommand> sutProvider,
        User user, KdfSettings kdfSettings, string orgSsoIdentifier, string masterPasswordHint)
    {
        // Arrange
        user.Key = null;
        user.PublicKey = null;
        user.PrivateKey = null;
        var model = CreateValidModel(user, null, kdfSettings, orgSsoIdentifier, masterPasswordHint);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(
            async () => await sutProvider.Sut.FinishProvisionAsync(user, model));
        Assert.Equal("Account keys are required.", exception.Message);
    }

    [Theory]
    [BitAutoData]
    public async Task FinishProvisionAsync_InvalidOrgSsoIdentifier_ThrowsBadRequestException(
        SutProvider<FinishSsoJitProvisionMasterPasswordCommand> sutProvider,
        User user, UserAccountKeysData accountKeys, KdfSettings kdfSettings, string orgSsoIdentifier, string masterPasswordHint)
    {
        // Arrange
        user.Key = null;
        user.PublicKey = null;
        user.PrivateKey = null;
        var model = CreateValidModel(user, accountKeys, kdfSettings, orgSsoIdentifier, masterPasswordHint);

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByIdentifierAsync(orgSsoIdentifier)
            .ReturnsNull();

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(
            async () => await sutProvider.Sut.FinishProvisionAsync(user, model));
        Assert.Equal("Organization SSO identifier is invalid.", exception.Message);
    }

    [Theory]
    [BitAutoData]
    public async Task FinishProvisionAsync_UserNotFoundInOrganization_ThrowsBadRequestException(
        SutProvider<FinishSsoJitProvisionMasterPasswordCommand> sutProvider,
        User user, UserAccountKeysData accountKeys, KdfSettings kdfSettings, Organization org, string masterPasswordHint)
    {
        // Arrange
        user.Key = null;
        user.PublicKey = null;
        user.PrivateKey = null;
        var model = CreateValidModel(user, accountKeys, kdfSettings, org.Identifier, masterPasswordHint);

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByIdentifierAsync(org.Identifier)
            .Returns(org);

        sutProvider.GetDependency<IGetOrganizationUserForUserQuery>()
            .GetAsync(org.Id, user)
            .ReturnsNull();

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(
            async () => await sutProvider.Sut.FinishProvisionAsync(user, model));
        Assert.Equal("User not found within organization.", exception.Message);
    }

    [Theory]
    [BitAutoData]
    public async Task FinishProvisionAsync_KeyIdSupplied_RecordsTheUserKeyId(
        SutProvider<FinishSsoJitProvisionMasterPasswordCommand> sutProvider,
        User user, UserAccountKeysData accountKeys, KdfSettings kdfSettings,
        Organization org, OrganizationUser orgUser, string masterPasswordHint)
    {
        // Arrange - this flow provisions the user key, so the supplied key id is authoritative
        user.Key = null;
        user.PublicKey = null;
        user.PrivateKey = null;
        var keyId = KeyId.FromHexEncodedString("0123456789abcdef0123456789abcdef")!;
        var model = CreateValidModel(user, accountKeys, kdfSettings, org.Identifier, masterPasswordHint, keyId);

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByIdentifierAsync(org.Identifier)
            .Returns(org);

        sutProvider.GetDependency<IGetOrganizationUserForUserQuery>()
            .GetAsync(org.Id, user)
            .Returns(orgUser);

        DatabaseTransactionAction setAccountKeys = (connection, transaction) => Task.CompletedTask;
        sutProvider.GetDependency<IUserRepository>()
            .SetV2AccountCryptographicState(user.Id, model.AccountKeys!)
            .Returns(setAccountKeys);

        DatabaseTransactionAction mockUpdateUserData = (connection, transaction) => Task.CompletedTask;
        sutProvider.GetDependency<IMasterPasswordService>()
            .BuildUpdateUserDelegateSetInitialMasterPassword(user, Arg.Any<SetInitialPasswordData>())
            .Returns(mockUpdateUserData);

        DatabaseTransactionAction mockSetUserKeyId = (connection, transaction) => Task.CompletedTask;
        sutProvider.GetDependency<IUserRepository>()
            .SetUserKeyId(user.Id, keyId)
            .Returns(mockSetUserKeyId);

        // Act
        await sutProvider.Sut.FinishProvisionAsync(user, model);

        // Assert
        sutProvider.GetDependency<IUserRepository>().Received(1).SetUserKeyId(user.Id, keyId);
        await sutProvider.GetDependency<IUserRepository>().Received(1)
            .ExecuteInTransactionAsync(Arg.Is<IEnumerable<DatabaseTransactionAction>>(actions =>
                actions.SequenceEqual(new[] { setAccountKeys, mockUpdateUserData, mockSetUserKeyId })));
    }

    [Theory]
    [BitAutoData]
    public async Task FinishProvisionAsync_AcceptOrganizationInviteTrue_AcceptsOrgUser(
        SutProvider<FinishSsoJitProvisionMasterPasswordCommand> sutProvider,
        User user, UserAccountKeysData accountKeys, KdfSettings kdfSettings,
        Organization org, OrganizationUser orgUser, string masterPasswordHint)
    {
        // Arrange
        user.Key = null;
        user.PublicKey = null;
        user.PrivateKey = null;
        orgUser.Status = OrganizationUserStatusType.Invited;
        var model = CreateValidModel(user, accountKeys, kdfSettings, org.Identifier, masterPasswordHint);
        ArrangeOrgAndOrgUser(sutProvider, user, org, orgUser);

        // Act
        await sutProvider.Sut.FinishProvisionAsync(user, model, acceptOrganizationInvite: true);

        // Assert
        await sutProvider.GetDependency<IAcceptOrgUserCommand>().Received(1)
            .AcceptOrgUserAsync(orgUser, user, sutProvider.GetDependency<IUserService>());
    }

    [Theory]
    [BitAutoData]
    public async Task FinishProvisionAsync_AcceptOrganizationInviteFalse_SetsPasswordAndKeysAndDoesNotAcceptOrgUser(
        SutProvider<FinishSsoJitProvisionMasterPasswordCommand> sutProvider,
        User user, UserAccountKeysData accountKeys, KdfSettings kdfSettings,
        Organization org, OrganizationUser orgUser, string masterPasswordHint)
    {
        // Arrange
        user.Key = null;
        user.PublicKey = null;
        user.PrivateKey = null;
        orgUser.Status = OrganizationUserStatusType.Invited;
        var model = CreateValidModel(user, accountKeys, kdfSettings, org.Identifier, masterPasswordHint);
        ArrangeOrgAndOrgUser(sutProvider, user, org, orgUser);

        DatabaseTransactionAction setAccountKeys = (connection, transaction) => Task.CompletedTask;
        sutProvider.GetDependency<IUserRepository>()
            .SetV2AccountCryptographicState(user.Id, model.AccountKeys!)
            .Returns(setAccountKeys);

        DatabaseTransactionAction mockUpdateUserData = (connection, transaction) => Task.CompletedTask;
        sutProvider.GetDependency<IMasterPasswordService>()
            .BuildUpdateUserDelegateSetInitialMasterPassword(user, Arg.Any<SetInitialPasswordData>())
            .Returns(mockUpdateUserData);

        // Act
        await sutProvider.Sut.FinishProvisionAsync(user, model, acceptOrganizationInvite: false);

        // Assert
        await sutProvider.GetDependency<IUserRepository>().Received(1)
            .ExecuteInTransactionAsync(Arg.Is<IEnumerable<DatabaseTransactionAction>>(actions =>
                actions.SequenceEqual(new[] { setAccountKeys, mockUpdateUserData })));
        await sutProvider.GetDependency<IEventService>().Received(1)
            .LogUserEventAsync(user.Id, EventType.User_ChangedPassword);
        await sutProvider.GetDependency<IAcceptOrgUserCommand>().DidNotReceiveWithAnyArgs()
            .AcceptOrgUserAsync(default!, default!, default!);
        Assert.Equal(OrganizationUserStatusType.Invited, orgUser.Status);
    }

    private static void ArrangeOrgAndOrgUser(SutProvider<FinishSsoJitProvisionMasterPasswordCommand> sutProvider,
        User user, Organization org, OrganizationUser orgUser)
    {
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByIdentifierAsync(org.Identifier)
            .Returns(org);

        sutProvider.GetDependency<IGetOrganizationUserForUserQuery>()
            .GetAsync(org.Id, user)
            .Returns(orgUser);
    }

    private static SetInitialMasterPasswordDataModel CreateValidModel(
        User user, UserAccountKeysData? accountKeys, KdfSettings kdfSettings,
        string orgSsoIdentifier, string? masterPasswordHint, KeyId? containedKeyId = null)
    {
        var salt = user.GetMasterPasswordSalt();
        return new SetInitialMasterPasswordDataModel
        {
            MasterPasswordAuthentication = new MasterPasswordAuthenticationData
            {
                Salt = salt,
                MasterPasswordAuthenticationHash = "hash",
                Kdf = kdfSettings
            },
            MasterPasswordUnlock = new MasterPasswordUnlockData
            {
                Salt = salt,
                MasterKeyWrappedUserKey = "wrapped-key",
                Kdf = kdfSettings,
                ContainedKeyId = containedKeyId
            },
            AccountKeys = accountKeys,
            OrgSsoIdentifier = orgSsoIdentifier,
            MasterPasswordHint = masterPasswordHint
        };
    }
}
