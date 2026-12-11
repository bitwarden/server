using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.Models.Data.Organizations.Policies;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.GetOrganizationUserForUser;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.UpdateUserResetPasswordEnrollment;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.KeyManagement.Models.Data;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Core.Test.AutoFixture.OrganizationUserFixtures;
using Bit.Core.Utilities;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using Xunit;

namespace Bit.Core.Test.AdminConsole.OrganizationFeatures.OrganizationUsers.UpdateUserResetPasswordEnrollment;

[SutProviderCustomize]
public class UpdateUserResetPasswordEnrollmentCommandTests
{
    private const string ValidResetPasswordKey = "4.YWJjZA==";
    private const string ContainedKeyId = "0123456789abcdef0123456789abcdef";
    private const string OtherKeyId = "fedcba9876543210fedcba9876543210";

    [Theory, BitAutoData]
    public async Task UpdateUserResetPasswordEnrollmentAsync_WhenKeyIsProvided_EnrollsUser(
        Guid organizationId, Guid callingUserId,
        OrganizationUser orgUser, Organization org,
        SutProvider<UpdateUserResetPasswordEnrollmentCommand> sutProvider)
    {
        SetupValidRequest(sutProvider, organizationId, callingUserId, orgUser, org);
        // Left from an earlier key, which the new key replaces
        orgUser.ResetPasswordKeyContainedKeyId = ContainedKeyId;

        await sutProvider.Sut.UpdateUserResetPasswordEnrollmentAsync(
            organizationId, callingUserId, ValidResetPasswordKey, null, callingUserId);

        Assert.Equal(ValidResetPasswordKey, orgUser.ResetPasswordKey);
        Assert.Null(orgUser.ResetPasswordKeyContainedKeyId);
        await sutProvider.GetDependency<IUserRepository>().DidNotReceiveWithAnyArgs().GetByIdAsync(default);
        await sutProvider.GetDependency<IOrganizationUserRepository>().Received(1).ReplaceAsync(orgUser);
        await sutProvider.GetDependency<IEventService>().Received(1).LogOrganizationUserEventAsync(
            orgUser, EventType.OrganizationUser_ResetPassword_Enroll);
    }

    [Theory, BitAutoData]
    public async Task UpdateUserResetPasswordEnrollmentAsync_WhenKeyIsNull_WithdrawsUser(
        Guid organizationId, Guid callingUserId,
        OrganizationUser orgUser, Organization org,
        SutProvider<UpdateUserResetPasswordEnrollmentCommand> sutProvider)
    {
        SetupValidRequest(sutProvider, organizationId, callingUserId, orgUser, org);
        orgUser.ResetPasswordKeyContainedKeyId = ContainedKeyId;

        await sutProvider.Sut.UpdateUserResetPasswordEnrollmentAsync(
            organizationId, callingUserId, null, null, callingUserId);

        Assert.Null(orgUser.ResetPasswordKey);
        Assert.Null(orgUser.ResetPasswordKeyContainedKeyId);
        await sutProvider.GetDependency<IOrganizationUserRepository>().Received(1).ReplaceAsync(orgUser);
        await sutProvider.GetDependency<IEventService>().Received(1).LogOrganizationUserEventAsync(
            orgUser, EventType.OrganizationUser_ResetPassword_Withdraw);
    }

    [Theory, BitAutoData]
    public async Task UpdateUserResetPasswordEnrollmentAsync_WhenContainedKeyIdMatchesUserKeyId_StoresContainedKeyId(
        Guid organizationId, Guid callingUserId,
        OrganizationUser orgUser, Organization org, User user,
        SutProvider<UpdateUserResetPasswordEnrollmentCommand> sutProvider)
    {
        SetupValidRequest(sutProvider, organizationId, callingUserId, orgUser, org);
        SetupUser(sutProvider, callingUserId, user, ContainedKeyId);

        await sutProvider.Sut.UpdateUserResetPasswordEnrollmentAsync(organizationId, callingUserId,
            ValidResetPasswordKey, KeyId.FromHexEncodedString(ContainedKeyId), callingUserId);

        await sutProvider.GetDependency<IOrganizationUserRepository>().Received(1).ReplaceAsync(
            Arg.Is<OrganizationUser>(o =>
                o.ResetPasswordKey == ValidResetPasswordKey && o.ResetPasswordKeyContainedKeyId == ContainedKeyId));
    }

    [Theory, BitAutoData]
    public async Task UpdateUserResetPasswordEnrollmentAsync_WhenContainedKeyIdIsNotUserKeyId_ThrowsUserKeyNotCurrent(
        Guid organizationId, Guid callingUserId,
        OrganizationUser orgUser, Organization org, User user,
        SutProvider<UpdateUserResetPasswordEnrollmentCommand> sutProvider)
    {
        SetupValidRequest(sutProvider, organizationId, callingUserId, orgUser, org);
        // The client wrapped a user key that a rotation on another device replaced
        SetupUser(sutProvider, callingUserId, user, OtherKeyId);

        await Assert.ThrowsAsync<ResetPasswordKeyUserKeyNotCurrentException>(() =>
            sutProvider.Sut.UpdateUserResetPasswordEnrollmentAsync(organizationId, callingUserId,
                ValidResetPasswordKey, KeyId.FromHexEncodedString(ContainedKeyId), callingUserId));

        await sutProvider.GetDependency<IOrganizationUserRepository>().DidNotReceiveWithAnyArgs()
            .ReplaceAsync(default!);
        await sutProvider.GetDependency<IEventService>().DidNotReceiveWithAnyArgs()
            .LogOrganizationUserEventAsync(default(OrganizationUser)!, default);
    }

    [Theory, BitAutoData]
    public async Task UpdateUserResetPasswordEnrollmentAsync_WhenUserHasNoUserKeyId_StoresNoContainedKeyId(
        Guid organizationId, Guid callingUserId,
        OrganizationUser orgUser, Organization org, User user,
        SutProvider<UpdateUserResetPasswordEnrollmentCommand> sutProvider)
    {
        SetupValidRequest(sutProvider, organizationId, callingUserId, orgUser, org);
        // Nothing to check the client's id against
        SetupUser(sutProvider, callingUserId, user, userKeyId: null);

        await sutProvider.Sut.UpdateUserResetPasswordEnrollmentAsync(organizationId, callingUserId,
            ValidResetPasswordKey, KeyId.FromHexEncodedString(ContainedKeyId), callingUserId);

        await sutProvider.GetDependency<IOrganizationUserRepository>().Received(1).ReplaceAsync(
            Arg.Is<OrganizationUser>(o =>
                o.ResetPasswordKey == ValidResetPasswordKey && o.ResetPasswordKeyContainedKeyId == null));
    }

    [Theory, BitAutoData]
    public async Task UpdateUserResetPasswordEnrollmentAsync_WhenMemberIsInvited_EnrollsUser(
        Guid organizationId, Guid callingUserId,
        [OrganizationUser(OrganizationUserStatusType.Invited)] OrganizationUser orgUser, Organization org,
        SutProvider<UpdateUserResetPasswordEnrollmentCommand> sutProvider)
    {
        SetupValidRequest(sutProvider, organizationId, callingUserId, orgUser, org);
        orgUser.UserId = null;

        await sutProvider.Sut.UpdateUserResetPasswordEnrollmentAsync(
            organizationId, callingUserId, ValidResetPasswordKey, null, callingUserId);

        Assert.Equal(ValidResetPasswordKey, orgUser.ResetPasswordKey);
        await sutProvider.GetDependency<IOrganizationUserRepository>().Received(1).ReplaceAsync(orgUser);
    }

    [Theory, BitAutoData]
    public async Task UpdateUserResetPasswordEnrollmentAsync_WhenInvitedMemberIsNotCallingUsers_ThrowsBadRequest(
        Guid organizationId, Guid userId, Guid callingUserId,
        [OrganizationUser(OrganizationUserStatusType.Invited)] OrganizationUser orgUser, Organization org,
        SutProvider<UpdateUserResetPasswordEnrollmentCommand> sutProvider)
    {
        SetupValidRequest(sutProvider, organizationId, userId, orgUser, org);
        orgUser.UserId = null;

        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.UpdateUserResetPasswordEnrollmentAsync(
                organizationId, userId, ValidResetPasswordKey, null, callingUserId));

        Assert.Contains(new ConfirmUserNotValidError().Message, exception.Message);
        await sutProvider.GetDependency<IOrganizationUserRepository>().DidNotReceiveWithAnyArgs()
            .ReplaceAsync(default!);
    }

    [Theory, BitAutoData]
    public async Task UpdateUserResetPasswordEnrollmentAsync_WhenKeyIsProvided_ClearsV2UpgradeToken(
        Guid organizationId, Guid callingUserId, string v2UpgradeToken,
        OrganizationUser orgUser, Organization org,
        SutProvider<UpdateUserResetPasswordEnrollmentCommand> sutProvider)
    {
        SetupValidRequest(sutProvider, organizationId, callingUserId, orgUser, org);
        orgUser.V2UpgradeToken = v2UpgradeToken;

        await sutProvider.Sut.UpdateUserResetPasswordEnrollmentAsync(
            organizationId, callingUserId, ValidResetPasswordKey, null, callingUserId);

        await sutProvider.GetDependency<IOrganizationUserRepository>().Received(1).ReplaceAsync(
            Arg.Is<OrganizationUser>(ou => ou.Id == orgUser.Id && ou.V2UpgradeToken == null));
    }

    [Theory, BitAutoData]
    public async Task UpdateUserResetPasswordEnrollmentAsync_WhenKeyIsNull_ClearsV2UpgradeToken(
        Guid organizationId, Guid callingUserId, string v2UpgradeToken,
        OrganizationUser orgUser, Organization org,
        SutProvider<UpdateUserResetPasswordEnrollmentCommand> sutProvider)
    {
        SetupValidRequest(sutProvider, organizationId, callingUserId, orgUser, org);
        orgUser.V2UpgradeToken = v2UpgradeToken;

        await sutProvider.Sut.UpdateUserResetPasswordEnrollmentAsync(
            organizationId, callingUserId, null, null, callingUserId);

        await sutProvider.GetDependency<IOrganizationUserRepository>().Received(1).ReplaceAsync(
            Arg.Is<OrganizationUser>(ou => ou.Id == orgUser.Id && ou.V2UpgradeToken == null));
    }

    [Theory]
    [BitAutoData("")]
    [BitAutoData(" ")]
    public async Task UpdateUserResetPasswordEnrollmentAsync_WhenKeyIsBlank_WithdrawsUser(
        string resetPasswordKey, Guid organizationId, Guid callingUserId,
        OrganizationUser orgUser, Organization org,
        SutProvider<UpdateUserResetPasswordEnrollmentCommand> sutProvider)
    {
        SetupValidRequest(sutProvider, organizationId, callingUserId, orgUser, org);

        await sutProvider.Sut.UpdateUserResetPasswordEnrollmentAsync(
            organizationId, callingUserId, resetPasswordKey, null, callingUserId);

        Assert.Null(orgUser.ResetPasswordKey);
        await sutProvider.GetDependency<IOrganizationUserRepository>().Received(1).ReplaceAsync(orgUser);
        await sutProvider.GetDependency<IEventService>().Received(1).LogOrganizationUserEventAsync(
            orgUser, EventType.OrganizationUser_ResetPassword_Withdraw);
    }

    [Theory]
    [BitAutoData("x")]
    [BitAutoData("not-a-key")]
    [BitAutoData("2.enc-key")]
    public async Task UpdateUserResetPasswordEnrollmentAsync_WhenKeyIsNotAnEncryptedString_ThrowsBadRequest(
        string resetPasswordKey, Guid organizationId, Guid callingUserId,
        OrganizationUser orgUser, Organization org,
        SutProvider<UpdateUserResetPasswordEnrollmentCommand> sutProvider)
    {
        SetupValidRequest(sutProvider, organizationId, callingUserId, orgUser, org);

        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.UpdateUserResetPasswordEnrollmentAsync(
                organizationId, callingUserId, resetPasswordKey, null, callingUserId));

        Assert.Contains(new InvalidResetPasswordKeyError().Message, exception.Message);
        await sutProvider.GetDependency<IOrganizationUserRepository>().DidNotReceive()
            .ReplaceAsync(Arg.Any<OrganizationUser>());
        await sutProvider.GetDependency<IEventService>().DidNotReceive()
            .LogOrganizationUserEventAsync(Arg.Any<OrganizationUser>(), Arg.Any<EventType>());
    }

    [Theory, BitAutoData]
    public async Task UpdateUserResetPasswordEnrollmentAsync_WhenUserNotFound_ThrowsBadRequest(
        Guid organizationId, Guid callingUserId, string resetPasswordKey,
        SutProvider<UpdateUserResetPasswordEnrollmentCommand> sutProvider)
    {
        sutProvider.GetDependency<IGetOrganizationUserForUserQuery>()
            .GetAsync(organizationId, callingUserId)
            .Returns((OrganizationUser)null);

        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.UpdateUserResetPasswordEnrollmentAsync(
                organizationId, callingUserId, resetPasswordKey, null, callingUserId));

        Assert.Contains(new ConfirmUserNotValidError().Message, exception.Message);
    }

    [Theory, BitAutoData]
    public async Task UpdateUserResetPasswordEnrollmentAsync_WhenCallingUserIdIsNull_ThrowsBadRequest(
        Guid organizationId, Guid userId, string resetPasswordKey,
        OrganizationUser orgUser,
        SutProvider<UpdateUserResetPasswordEnrollmentCommand> sutProvider)
    {
        orgUser.UserId = userId;
        orgUser.OrganizationId = organizationId;
        sutProvider.GetDependency<IGetOrganizationUserForUserQuery>()
            .GetAsync(organizationId, userId)
            .Returns(orgUser);

        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.UpdateUserResetPasswordEnrollmentAsync(
                organizationId, userId, resetPasswordKey, null, null));

        Assert.Contains(new ConfirmUserNotValidError().Message, exception.Message);
    }

    [Theory, BitAutoData]
    public async Task UpdateUserResetPasswordEnrollmentAsync_WhenUserIdMismatch_ThrowsBadRequest(
        Guid organizationId, Guid callingUserId, string resetPasswordKey,
        OrganizationUser orgUser,
        SutProvider<UpdateUserResetPasswordEnrollmentCommand> sutProvider)
    {
        orgUser.UserId = Guid.NewGuid();
        orgUser.OrganizationId = organizationId;
        SetupOrgUser(sutProvider, organizationId, callingUserId, orgUser);

        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.UpdateUserResetPasswordEnrollmentAsync(
                organizationId, callingUserId, resetPasswordKey, null, callingUserId));

        Assert.Contains(new ConfirmUserNotValidError().Message, exception.Message);
    }

    [Theory, BitAutoData]
    public async Task UpdateUserResetPasswordEnrollmentAsync_WhenOrganizationIdMismatch_ThrowsBadRequest(
        Guid organizationId, Guid callingUserId, string resetPasswordKey,
        OrganizationUser orgUser,
        SutProvider<UpdateUserResetPasswordEnrollmentCommand> sutProvider)
    {
        orgUser.UserId = callingUserId;
        orgUser.OrganizationId = Guid.NewGuid();
        SetupOrgUser(sutProvider, organizationId, callingUserId, orgUser);

        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.UpdateUserResetPasswordEnrollmentAsync(
                organizationId, callingUserId, resetPasswordKey, null, callingUserId));

        Assert.Contains(new ConfirmUserNotValidError().Message, exception.Message);
    }

    [Theory, BitAutoData]
    public async Task UpdateUserResetPasswordEnrollmentAsync_WhenOrganizationNotFound_ThrowsBadRequest(
        Guid organizationId, Guid callingUserId, string resetPasswordKey,
        OrganizationUser orgUser,
        SutProvider<UpdateUserResetPasswordEnrollmentCommand> sutProvider)
    {
        orgUser.UserId = callingUserId;
        orgUser.OrganizationId = organizationId;
        SetupOrgUser(sutProvider, organizationId, callingUserId, orgUser);

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByIdAsync(organizationId)
            .Returns((Organization)null);

        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.UpdateUserResetPasswordEnrollmentAsync(
                organizationId, callingUserId, resetPasswordKey, null, callingUserId));

        Assert.Contains(new PasswordResetEnrollmentNotAllowedError().Message, exception.Message);
    }

    [Theory, BitAutoData]
    public async Task UpdateUserResetPasswordEnrollmentAsync_WhenOrgDoesNotUseResetPassword_ThrowsBadRequest(
        Guid organizationId, Guid callingUserId, string resetPasswordKey,
        OrganizationUser orgUser, Organization org,
        SutProvider<UpdateUserResetPasswordEnrollmentCommand> sutProvider)
    {
        orgUser.UserId = callingUserId;
        orgUser.OrganizationId = organizationId;
        org.UseResetPassword = false;
        SetupOrgUser(sutProvider, organizationId, callingUserId, orgUser);

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByIdAsync(organizationId)
            .Returns(org);

        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.UpdateUserResetPasswordEnrollmentAsync(
                organizationId, callingUserId, resetPasswordKey, null, callingUserId));

        Assert.Contains(new PasswordResetEnrollmentNotAllowedError().Message, exception.Message);
    }

    [Theory, BitAutoData]
    public async Task UpdateUserResetPasswordEnrollmentAsync_WhenPolicyNotEnabled_ThrowsBadRequest(
        Guid organizationId, Guid callingUserId, string resetPasswordKey,
        OrganizationUser orgUser, Organization org,
        SutProvider<UpdateUserResetPasswordEnrollmentCommand> sutProvider)
    {
        orgUser.UserId = callingUserId;
        orgUser.OrganizationId = organizationId;
        org.UseResetPassword = true;

        sutProvider.GetDependency<IGetOrganizationUserForUserQuery>()
            .GetAsync(organizationId, callingUserId)
            .Returns(orgUser);

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByIdAsync(organizationId)
            .Returns(org);

        sutProvider.GetDependency<IPolicyQuery>()
            .RunAsync(organizationId, PolicyType.ResetPassword)
            .Returns(new PolicyStatus(organizationId, PolicyType.ResetPassword,
                new Policy { Enabled = false }));

        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.UpdateUserResetPasswordEnrollmentAsync(
                organizationId, callingUserId, resetPasswordKey, null, callingUserId));

        Assert.Contains(new PasswordResetPolicyNotEnabledError().Message, exception.Message);
    }

    [Theory, BitAutoData]
    public async Task UpdateUserResetPasswordEnrollmentAsync_WhenAutoEnrollEnabledAndKeyIsNull_ThrowsBadRequest(
        Guid organizationId, Guid callingUserId,
        OrganizationUser orgUser, Organization org,
        SutProvider<UpdateUserResetPasswordEnrollmentCommand> sutProvider)
    {
        var policyData = CoreHelpers.ClassToJsonData(new ResetPasswordDataModel { AutoEnrollEnabled = true });
        SetupValidRequest(sutProvider, organizationId, callingUserId, orgUser, org, policyData);

        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.UpdateUserResetPasswordEnrollmentAsync(
                organizationId, callingUserId, null, null, callingUserId));

        Assert.Contains("Due to an Enterprise policy, you are not allowed to withdraw from account recovery.", exception.Message);
    }

    [Theory]
    [BitAutoData("")]
    [BitAutoData(" ")]
    public async Task UpdateUserResetPasswordEnrollmentAsync_WhenAutoEnrollEnabledAndKeyIsBlank_ThrowsBadRequest(
        string resetPasswordKey, Guid organizationId, Guid callingUserId,
        OrganizationUser orgUser, Organization org,
        SutProvider<UpdateUserResetPasswordEnrollmentCommand> sutProvider)
    {
        var policyData = CoreHelpers.ClassToJsonData(new ResetPasswordDataModel { AutoEnrollEnabled = true });
        SetupValidRequest(sutProvider, organizationId, callingUserId, orgUser, org, policyData);

        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.UpdateUserResetPasswordEnrollmentAsync(
                organizationId, callingUserId, resetPasswordKey, null, callingUserId));

        Assert.Contains("Due to an Enterprise policy, you are not allowed to withdraw from account recovery.", exception.Message);
        await sutProvider.GetDependency<IOrganizationUserRepository>().DidNotReceive()
            .ReplaceAsync(Arg.Any<OrganizationUser>());
        await sutProvider.GetDependency<IEventService>().DidNotReceive()
            .LogOrganizationUserEventAsync(Arg.Any<OrganizationUser>(), Arg.Any<EventType>());
    }

    private static void SetupUser(SutProvider<UpdateUserResetPasswordEnrollmentCommand> sutProvider,
        Guid userId, User user, string? userKeyId)
    {
        user.Id = userId;
        user.SetUserKeyId(KeyId.FromHexEncodedString(userKeyId));
        sutProvider.GetDependency<IUserRepository>().GetByIdAsync(userId).Returns(user);
    }

    private static void SetupOrgUser(
        SutProvider<UpdateUserResetPasswordEnrollmentCommand> sutProvider,
        Guid organizationId, Guid callingUserId, OrganizationUser orgUser)
    {
        sutProvider.GetDependency<IGetOrganizationUserForUserQuery>()
            .GetAsync(organizationId, callingUserId)
            .Returns(orgUser);
    }

    private static void SetupValidRequest(
        SutProvider<UpdateUserResetPasswordEnrollmentCommand> sutProvider,
        Guid organizationId,
        Guid callingUserId,
        OrganizationUser orgUser,
        Organization org,
        string? policyData = null)
    {
        orgUser.UserId = callingUserId;
        orgUser.OrganizationId = organizationId;
        org.UseResetPassword = true;

        sutProvider.GetDependency<IGetOrganizationUserForUserQuery>()
            .GetAsync(organizationId, callingUserId)
            .Returns(orgUser);

        sutProvider.GetDependency<IOrganizationRepository>()
            .GetByIdAsync(organizationId)
            .Returns(org);

        sutProvider.GetDependency<IPolicyQuery>()
            .RunAsync(organizationId, PolicyType.ResetPassword)
            .Returns(new PolicyStatus(organizationId, PolicyType.ResetPassword,
                new Policy { Enabled = true, Data = policyData }));
    }
}
