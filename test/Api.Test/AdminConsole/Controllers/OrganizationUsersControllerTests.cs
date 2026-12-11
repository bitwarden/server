using System.Security.Claims;
using Bit.Api.AdminConsole.Authorization;
using Bit.Api.AdminConsole.Authorization.Collections;
using Bit.Api.AdminConsole.Controllers;
using Bit.Api.AdminConsole.Models.Request.Organizations;
using Bit.Api.AdminConsole.Models.Response.Organizations;
using Bit.Core;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Models.Data.Organizations.Policies;
using Bit.Core.AdminConsole.OrganizationFeatures.AccountRecovery;
using Bit.Core.AdminConsole.OrganizationFeatures.InviteLinks;
using Bit.Core.AdminConsole.OrganizationFeatures.InviteLinks.Interfaces;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.AutoConfirmUser;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.BulkEnablePam;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.BulkEnableSecretsManager;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.GetOrganizationUserForUser;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.Interfaces;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.InviteUsers;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.UpdateUserResetPasswordEnrollment;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.PolicyRequirements;
using Bit.Core.AdminConsole.Utilities.v2.Results;
using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Repositories;
using Bit.Core.Context;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.KeyManagement.Models.Data;
using Bit.Core.Models.Api;
using Bit.Core.Models.Business;
using Bit.Core.Models.Data;
using Bit.Core.Models.Data.Organizations.OrganizationUsers;
using Bit.Core.OrganizationFeatures.OrganizationUsers.Interfaces;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Core.Utilities;
using Bit.HttpExtensions;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Bitwarden.Server.Sdk.Features;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using NSubstitute;
using OneOf.Types;
using Xunit;
using V2_BulkEnablePamCommand = Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.BulkEnablePam.v2;
using V2_UpdateUserCommand = Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.UpdateUser.v2;

namespace Bit.Api.Test.AdminConsole.Controllers;

[ControllerCustomize(typeof(OrganizationUsersController))]
[SutProviderCustomize]
public class OrganizationUsersControllerTests
{
    private const string _resetPasswordKeyContainedKeyId = "0123456789abcdef0123456789abcdef";
    private const string _otherKeyId = "fedcba9876543210fedcba9876543210";

    [Theory]
    [BitAutoData]
    public async Task BulkEnablePam_WhenCommandSucceeds_ReturnsNoContent(Organization organization,
        OrganizationUserBulkRequestModel model, SutProvider<OrganizationUsersController> sutProvider)
    {
        sutProvider.GetDependency<IBulkEnablePamCommand>()
            .BulkEnablePamAsync(organization, model.Ids)
            .Returns(new CommandResult(new None()));

        var result = await sutProvider.Sut.BulkEnablePamAsync(organization, model);

        Assert.IsType<NoContent>(result);
    }

    [Theory]
    [BitAutoData]
    public async Task BulkEnablePam_WhenCommandFails_ReturnsBadRequest(Organization organization,
        OrganizationUserBulkRequestModel model, SutProvider<OrganizationUsersController> sutProvider)
    {
        sutProvider.GetDependency<IBulkEnablePamCommand>()
            .BulkEnablePamAsync(organization, model.Ids)
            .Returns(new CommandResult(new V2_UpdateUserCommand.PamNotEnabled()));

        var result = await sutProvider.Sut.BulkEnablePamAsync(organization, model);

        var badRequest = Assert.IsType<BadRequest<ErrorResponseModel>>(result);
        Assert.Equal(new V2_UpdateUserCommand.PamNotEnabled().Message, badRequest.Value!.Message);
    }

    [Theory]
    [BitAutoData]
    public async Task BulkEnablePamVNext_PassesEachDistinctRequestedIdWithItsMemberOrNull(Organization organization,
        OrganizationUser organizationUser, Guid missingId, SutProvider<OrganizationUsersController> sutProvider)
    {
        var model = new OrganizationUserBulkRequestModel { Ids = [organizationUser.Id, missingId, organizationUser.Id] };
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetManyAsync(model.Ids)
            .Returns([organizationUser]);
        sutProvider.GetDependency<V2_BulkEnablePamCommand.IBulkEnablePamCommand>()
            .BulkEnablePamAsync(Arg.Any<V2_BulkEnablePamCommand.BulkEnablePamRequest>())
            .Returns(new CommandResult<ICollection<BulkCommandResult>>(new List<BulkCommandResult>()));

        await sutProvider.Sut.BulkEnablePamVNextAsync(organization, model);

        await sutProvider.GetDependency<V2_BulkEnablePamCommand.IBulkEnablePamCommand>()
            .Received(1)
            .BulkEnablePamAsync(Arg.Is<V2_BulkEnablePamCommand.BulkEnablePamRequest>(request =>
                request.Organization == organization
                && request.OrganizationUsers.Count == 2
                && request.OrganizationUsers[organizationUser.Id] == organizationUser
                && request.OrganizationUsers[missingId] == null));
    }

    [Theory]
    [BitAutoData]
    public async Task BulkEnableSecretsManagerVNext_PassesEachDistinctRequestedIdWithItsMemberOrNull(
        Organization organization, OrganizationUser organizationUser, Guid missingId,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        var model = new OrganizationUserBulkRequestModel { Ids = [organizationUser.Id, missingId, organizationUser.Id] };
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetManyAsync(model.Ids)
            .Returns([organizationUser]);
        sutProvider.GetDependency<IBulkEnableSecretsManagerCommand>()
            .BulkEnableSecretsManagerAsync(Arg.Any<BulkEnableSecretsManagerRequest>())
            .Returns(new CommandResult<ICollection<BulkCommandResult>>(new List<BulkCommandResult>()));

        await sutProvider.Sut.BulkEnableSecretsManagerVNextAsync(organization, model);

        await sutProvider.GetDependency<IBulkEnableSecretsManagerCommand>()
            .Received(1)
            .BulkEnableSecretsManagerAsync(Arg.Is<BulkEnableSecretsManagerRequest>(request =>
                request.Organization == organization
                && request.OrganizationUsers.Count == 2
                && request.OrganizationUsers[organizationUser.Id] == organizationUser
                && request.OrganizationUsers[missingId] == null));
    }

    [Theory]
    [BitAutoData]
    public async Task BulkEnableSecretsManagerVNext_ReturnsARowPerMemberWithItsErrorMessageOrEmpty(
        Organization organization, OrganizationUserBulkRequestModel model, Guid grantedId, Guid refusedId,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        List<BulkCommandResult> rows =
        [
            new BulkCommandResult(grantedId, new None()),
            new BulkCommandResult(refusedId, new AlreadyHasSecretsManagerAccess())
        ];
        sutProvider.GetDependency<IBulkEnableSecretsManagerCommand>()
            .BulkEnableSecretsManagerAsync(Arg.Is<BulkEnableSecretsManagerRequest>(request =>
                request.Organization == organization))
            .Returns(new CommandResult<ICollection<BulkCommandResult>>(rows));

        var result = await sutProvider.Sut.BulkEnableSecretsManagerVNextAsync(organization, model);

        var ok = Assert.IsType<Ok<Bit.Api.Models.Response.ListResponseModel<OrganizationUserBulkResponseModel>>>(result);
        Assert.Collection(ok.Value!.Data,
            row =>
            {
                Assert.Equal(grantedId, row.Id);
                Assert.Equal(string.Empty, row.Error);
            },
            row =>
            {
                Assert.Equal(refusedId, row.Id);
                Assert.Equal(new AlreadyHasSecretsManagerAccess().Message, row.Error);
            });
    }

    [Theory]
    [BitAutoData]
    public async Task BulkEnableSecretsManagerVNext_WhenCommandFails_ReturnsBadRequest(Organization organization,
        OrganizationUserBulkRequestModel model, SutProvider<OrganizationUsersController> sutProvider)
    {
        sutProvider.GetDependency<IBulkEnableSecretsManagerCommand>()
            .BulkEnableSecretsManagerAsync(Arg.Any<BulkEnableSecretsManagerRequest>())
            .Returns(new CommandResult<ICollection<BulkCommandResult>>(
                new V2_UpdateUserCommand.CannotAutoscaleSecretsManagerSeatsOnSelfHost()));

        var result = await sutProvider.Sut.BulkEnableSecretsManagerVNextAsync(organization, model);

        var badRequest = Assert.IsType<BadRequest<ErrorResponseModel>>(result);
        Assert.Equal(new V2_UpdateUserCommand.CannotAutoscaleSecretsManagerSeatsOnSelfHost().Message,
            badRequest.Value!.Message);
    }

    [Theory]
    [BitAutoData]
    public async Task PutResetPasswordEnrollment_InvitedUser_AcceptsInvite(Guid orgId, Guid userId, OrganizationUserResetPasswordEnrollmentRequestModel model,
        User user, OrganizationUser orgUser, SutProvider<OrganizationUsersController> sutProvider)
    {
        orgUser.Status = Core.Enums.OrganizationUserStatusType.Invited;
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(user);
        sutProvider.GetDependency<IUserService>().VerifySecretAsync(default, default).ReturnsForAnyArgs(true);
        sutProvider.GetDependency<IGetOrganizationUserForUserQuery>().GetAsync(default, default(User)!).ReturnsForAnyArgs(orgUser);

        await sutProvider.Sut.PutResetPasswordEnrollment(orgId, userId, model);

        await sutProvider.GetDependency<IAcceptOrgUserCommand>().Received(1).AcceptOrgUserByOrgIdAsync(orgId, user, sutProvider.GetDependency<IUserService>());
    }

    [Theory]
    [BitAutoData]
    public async Task PutResetPasswordEnrollment_ConfirmedUser_AcceptsInvite(Guid orgId, Guid userId, OrganizationUserResetPasswordEnrollmentRequestModel model,
        User user, OrganizationUser orgUser, SutProvider<OrganizationUsersController> sutProvider)
    {
        orgUser.Status = Core.Enums.OrganizationUserStatusType.Confirmed;
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(user);
        sutProvider.GetDependency<IUserService>().VerifySecretAsync(default, default).ReturnsForAnyArgs(true);
        sutProvider.GetDependency<IGetOrganizationUserForUserQuery>().GetAsync(default, default(User)!).ReturnsForAnyArgs(orgUser);

        await sutProvider.Sut.PutResetPasswordEnrollment(orgId, userId, model);

        await sutProvider.GetDependency<IAcceptOrgUserCommand>().Received(0).AcceptOrgUserByOrgIdAsync(orgId, user, sutProvider.GetDependency<IUserService>());
    }

    [Theory]
    [BitAutoData]
    public async Task PutResetPasswordEnrollment_PasswordValidationFails_Throws(Guid orgId, Guid userId, OrganizationUserResetPasswordEnrollmentRequestModel model,
        User user, SutProvider<OrganizationUsersController> sutProvider, OrganizationUser orgUser)
    {
        orgUser.Status = OrganizationUserStatusType.Confirmed;
        model.MasterPasswordHash = "NotThePassword";
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(user);
        sutProvider.GetDependency<ISsoConfigRepository>().GetByOrganizationIdAsync(default).ReturnsForAnyArgs((SsoConfig)null);
        await Assert.ThrowsAsync<BadRequestException>(async () => await sutProvider.Sut.PutResetPasswordEnrollment(orgId, userId, model));
    }

    [Theory]
    [BitAutoData]
    public async Task PutResetPasswordEnrollment_PasswordValidationPasses_Continues(Guid orgId, Guid userId, OrganizationUserResetPasswordEnrollmentRequestModel model,
        User user, OrganizationUser orgUser, SutProvider<OrganizationUsersController> sutProvider)
    {
        model.ResetPasswordKeyContainedKeyId = _resetPasswordKeyContainedKeyId;
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(user);
        sutProvider.GetDependency<IUserService>().VerifySecretAsync(user, model.MasterPasswordHash).Returns(true);
        sutProvider.GetDependency<ISsoConfigRepository>().GetByOrganizationIdAsync(default).ReturnsForAnyArgs((SsoConfig)null);
        sutProvider.GetDependency<IGetOrganizationUserForUserQuery>().GetAsync(default, default(User)!).ReturnsForAnyArgs(orgUser);
        await sutProvider.Sut.PutResetPasswordEnrollment(orgId, userId, model);
        await sutProvider.GetDependency<IUpdateUserResetPasswordEnrollmentCommand>().Received(1).UpdateUserResetPasswordEnrollmentAsync(
            orgId,
            userId,
            model.ResetPasswordKey,
            KeyId.FromHexEncodedString(_resetPasswordKeyContainedKeyId),
            user.Id
        );
    }

    [Theory]
    [BitAutoData]
    public async Task Accept_RequiresKnownUser(Guid orgId, Guid orgUserId, OrganizationUserAcceptRequestModel model,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs((User)null);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => sutProvider.Sut.Accept(orgId, orgUserId, model));
    }

    [Theory]
    [BitAutoData]
    public async Task Accept_WhenOrganizationUserNotFound_ThrowsNotFoundException(
        Guid orgId, Guid orgUserId, OrganizationUserAcceptRequestModel model, User user,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(user);
        sutProvider.GetDependency<IOrganizationUserRepository>().GetByIdAsync(orgUserId).Returns((OrganizationUser)null);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.Accept(orgId, orgUserId, model));
    }

    [Theory]
    [BitAutoData]
    public async Task Accept_WhenOrganizationIdMismatch_ThrowsNotFoundException(
        Guid orgId, Guid orgUserId, OrganizationUserAcceptRequestModel model, User user, OrganizationUser organizationUser,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        organizationUser.OrganizationId = Guid.NewGuid(); // Different org ID
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(user);
        sutProvider.GetDependency<IOrganizationUserRepository>().GetByIdAsync(orgUserId).Returns(organizationUser);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.Accept(orgId, orgUserId, model));
    }

    [Theory]
    [BitAutoData]
    public async Task Accept_NoMasterPasswordReset(Guid orgId, Guid orgUserId,
        OrganizationUserAcceptRequestModel model, User user, OrganizationUser organizationUser, SutProvider<OrganizationUsersController> sutProvider)
    {
        organizationUser.OrganizationId = orgId;
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs(user);
        sutProvider.GetDependency<IOrganizationUserRepository>().GetByIdAsync(orgUserId).Returns(organizationUser);

        var policyRequirement = new ResetPasswordPolicyRequirement([
            new PolicyDetails
            {
                OrganizationId = orgId,
                PolicyData = CoreHelpers.ClassToJsonData(new ResetPasswordDataModel { AutoEnrollEnabled = false })
            }
        ]);

        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<ResetPasswordPolicyRequirement>(user.Id)
            .Returns(policyRequirement);

        await sutProvider.Sut.Accept(orgId, orgUserId, model);

        await sutProvider.GetDependency<IAcceptOrgUserCommand>().Received(1)
            .AcceptOrgUserByEmailTokenAsync(orgUserId, user, model.Token, sutProvider.GetDependency<IUserService>());
        await sutProvider.GetDependency<IUpdateUserResetPasswordEnrollmentCommand>().DidNotReceiveWithAnyArgs()
            .UpdateUserResetPasswordEnrollmentAsync(default, default, default, default, default);
    }

    [Theory]
    [BitAutoData]
    public async Task Accept_WhenOrganizationUsePoliciesIsEnabledAndResetPolicyIsEnabled_ShouldHandleResetPassword(Guid orgId, Guid orgUserId,
        OrganizationUserAcceptRequestModel model, User user, OrganizationUser organizationUser,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange
        organizationUser.OrganizationId = orgId;
        model.ResetPasswordKeyContainedKeyId = _resetPasswordKeyContainedKeyId;

        var userService = sutProvider.GetDependency<IUserService>();
        userService.GetUserByPrincipalAsync(default).ReturnsForAnyArgs(user);
        sutProvider.GetDependency<IOrganizationUserRepository>().GetByIdAsync(orgUserId).Returns(organizationUser);

        var policyRequirement = new ResetPasswordPolicyRequirement([
            new PolicyDetails
            {
                OrganizationId = orgId,
                PolicyData = CoreHelpers.ClassToJsonData(new ResetPasswordDataModel { AutoEnrollEnabled = true })
            }
        ]);

        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<ResetPasswordPolicyRequirement>(user.Id)
            .Returns(policyRequirement);

        // Act
        await sutProvider.Sut.Accept(orgId, orgUserId, model);

        // Assert
        await sutProvider.GetDependency<IAcceptOrgUserCommand>().Received(1)
            .AcceptOrgUserByEmailTokenAsync(orgUserId, user, model.Token, userService);
        await sutProvider.GetDependency<IUpdateUserResetPasswordEnrollmentCommand>().Received(1)
            .UpdateUserResetPasswordEnrollmentAsync(orgId, user.Id, model.ResetPasswordKey,
                KeyId.FromHexEncodedString(_resetPasswordKeyContainedKeyId), user.Id);

        await userService.Received(1).GetUserByPrincipalAsync(default);
    }

    [Theory]
    [BitAutoData]
    public async Task Accept_WhenAutoEnrollEnabledAndContainedKeyIdIsStale_ThrowsUserKeyNotCurrentBeforeAccepting(Guid orgId,
        Guid orgUserId, OrganizationUserAcceptRequestModel model, User user, OrganizationUser organizationUser,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange
        organizationUser.OrganizationId = orgId;
        model.ResetPasswordKeyContainedKeyId = _resetPasswordKeyContainedKeyId;
        // A rotation on another device replaced the user key that the client wrapped
        user.SetUserKeyId(KeyId.FromHexEncodedString(_otherKeyId));

        var userService = sutProvider.GetDependency<IUserService>();
        userService.GetUserByPrincipalAsync(default).ReturnsForAnyArgs(user);
        sutProvider.GetDependency<IOrganizationUserRepository>().GetByIdAsync(orgUserId).Returns(organizationUser);

        var policyRequirement = new ResetPasswordPolicyRequirement([
            new PolicyDetails
            {
                OrganizationId = orgId,
                PolicyData = CoreHelpers.ClassToJsonData(new ResetPasswordDataModel { AutoEnrollEnabled = true })
            }
        ]);
        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<ResetPasswordPolicyRequirement>(user.Id)
            .Returns(policyRequirement);

        // Act
        await Assert.ThrowsAsync<ResetPasswordKeyUserKeyNotCurrentException>(() =>
            sutProvider.Sut.Accept(orgId, orgUserId, model));

        // Assert - the invite is not accepted
        await sutProvider.GetDependency<IAcceptOrgUserCommand>().DidNotReceiveWithAnyArgs()
            .AcceptOrgUserByEmailTokenAsync(default, default!, default!, default!);
        await sutProvider.GetDependency<IUpdateUserResetPasswordEnrollmentCommand>().DidNotReceiveWithAnyArgs()
            .UpdateUserResetPasswordEnrollmentAsync(default, default, default, default, default);
    }

    [Theory]
    [BitAutoData]
    public async Task Accept_WhenResetPolicyIsEnabled_WithAutoEnrollDisabled_ShouldNotResetPassword(Guid orgId, Guid orgUserId,
        OrganizationUserAcceptRequestModel model, User user, OrganizationUser organizationUser,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange
        organizationUser.OrganizationId = orgId;

        var userService = sutProvider.GetDependency<IUserService>();
        userService.GetUserByPrincipalAsync(default).ReturnsForAnyArgs(user);
        sutProvider.GetDependency<IOrganizationUserRepository>().GetByIdAsync(orgUserId).Returns(organizationUser);

        var policyRequirement = new ResetPasswordPolicyRequirement([
            new PolicyDetails
            {
                OrganizationId = orgId,
                PolicyData = CoreHelpers.ClassToJsonData(new ResetPasswordDataModel { AutoEnrollEnabled = false })
            }
        ]);

        sutProvider.GetDependency<IPolicyRequirementQuery>().GetAsync<ResetPasswordPolicyRequirement>(user.Id)
            .Returns(policyRequirement);

        // Act
        await sutProvider.Sut.Accept(orgId, orgUserId, model);

        // Assert
        await userService.Received(1).GetUserByPrincipalAsync(default);
        await sutProvider.GetDependency<IAcceptOrgUserCommand>().Received(1)
            .AcceptOrgUserByEmailTokenAsync(orgUserId, user, model.Token, userService);
        await sutProvider.GetDependency<IUpdateUserResetPasswordEnrollmentCommand>().DidNotReceiveWithAnyArgs()
            .UpdateUserResetPasswordEnrollmentAsync(default, default, default, default, default);
    }

    [Theory]
    [BitAutoData]
    public async Task Invite_Success(Guid orgId, OrganizationUserInviteRequestModel model,
        Guid userId, SutProvider<OrganizationUsersController> sutProvider)
    {
        sutProvider.GetDependency<ICurrentContext>().ManageUsers(orgId).Returns(true);
        sutProvider.GetDependency<IAuthorizationService>()
            .AuthorizeAsync(Arg.Any<ClaimsPrincipal>(),
                Arg.Any<IEnumerable<Collection>>(),
                Arg.Is<IEnumerable<IAuthorizationRequirement>>(reqs => reqs.Contains(BulkCollectionOperations.ModifyUserAccess)))
            .Returns(AuthorizationResult.Success());
        sutProvider.GetDependency<IUserService>().GetProperUserId(Arg.Any<ClaimsPrincipal>()).Returns(userId);

        await sutProvider.Sut.Invite(orgId, model);

        await sutProvider.GetDependency<IOrganizationService>().Received(1).InviteUsersAsync(orgId,
            userId, systemUser: null, Arg.Is<IEnumerable<(OrganizationUserInvite, string)>>(invites =>
                invites.Count() == 1 &&
                invites.First().Item1.Emails.SequenceEqual(model.Emails) &&
                invites.First().Item1.Type == model.Type &&
                invites.First().Item1.AccessSecretsManager == model.AccessSecretsManager));
    }

    [Theory]
    [BitAutoData]
    public async Task Invite_NotAuthorizedToGiveAccessToCollections_Throws(Guid orgId, OrganizationUserInviteRequestModel model,
        Guid userId, SutProvider<OrganizationUsersController> sutProvider)
    {
        sutProvider.GetDependency<ICurrentContext>().ManageUsers(orgId).Returns(true);
        sutProvider.GetDependency<IAuthorizationService>()
            .AuthorizeAsync(Arg.Any<ClaimsPrincipal>(),
                Arg.Any<IEnumerable<Collection>>(),
                Arg.Is<IEnumerable<IAuthorizationRequirement>>(reqs => reqs.Contains(BulkCollectionOperations.ModifyUserAccess)))
            .Returns(AuthorizationResult.Failed());
        sutProvider.GetDependency<IUserService>().GetProperUserId(Arg.Any<ClaimsPrincipal>()).Returns(userId);

        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.Invite(orgId, model));
    }

    [Theory, BitAutoData]
    public async Task Get_ReturnsUser(
        OrganizationUserUserDetails organizationUser, ICollection<CollectionAccessSelection> collections,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        organizationUser.Permissions = null;

        sutProvider.GetDependency<ICurrentContext>()
            .ManageUsers(organizationUser.OrganizationId)
            .Returns(true);

        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetDetailsByIdWithSharedCollectionsAsync(organizationUser.Id)
            .Returns((organizationUser, collections));

        sutProvider.GetDependency<IGetOrganizationUsersClaimedStatusQuery>()
            .GetUsersOrganizationClaimedStatusAsync(organizationUser.OrganizationId, Arg.Is<IEnumerable<Guid>>(ids => ids.Contains(organizationUser.Id)))
            .Returns(new Dictionary<Guid, bool> { { organizationUser.Id, true } });

        var response = await sutProvider.Sut.Get(organizationUser.OrganizationId, organizationUser.Id, false);

        Assert.Equal(organizationUser.Id, response.Id);
        Assert.True(response.ClaimedByOrganization);
    }

    [Theory]
    [BitAutoData]
    public async Task GetMany_ReturnsUsers(
        ICollection<OrganizationUserUserDetails> organizationUsers, Guid orgId,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        GetMany_Setup(orgId, organizationUsers, sutProvider);
        var response = await sutProvider.Sut.GetAll(orgId, false, false);

        Assert.True(response.Data.All(r => organizationUsers.Any(ou => ou.Id == r.Id)));
    }

    [Theory]
    [BitAutoData]
    public async Task GetAccountRecoveryDetails_ReturnsDetails(
        Guid organizationId,
        OrganizationUserBulkRequestModel bulkRequestModel,
        ICollection<OrganizationUserResetPasswordDetails> resetPasswordDetails,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        var organizationUsers = MockAccountRecoveryCandidates(sutProvider, organizationId, bulkRequestModel);
        foreach (var organizationUser in organizationUsers)
        {
            MockCanRecoverAccount(sutProvider, organizationUser, true);
        }

        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetManyAccountRecoveryDetailsByOrganizationUserAsync(organizationId,
                Arg.Is<IEnumerable<Guid>>(ids => ids.SequenceEqual(organizationUsers.Select(ou => ou.Id))))
            .Returns(resetPasswordDetails);

        var response = await sutProvider.Sut.GetAccountRecoveryDetails(organizationId, bulkRequestModel);

        Assert.Equal(resetPasswordDetails.Count, response.Data.Count());
        Assert.True(response.Data.All(r =>
            resetPasswordDetails.Any(ou =>
                ou.OrganizationUserId == r.OrganizationUserId &&
                ou.Kdf == r.Kdf &&
                ou.KdfIterations == r.KdfIterations &&
                ou.KdfMemory == r.KdfMemory &&
                ou.KdfParallelism == r.KdfParallelism &&
                ou.ResetPasswordKey == r.ResetPasswordKey &&
                ou.EncryptedPrivateKey == r.EncryptedPrivateKey &&
                ou.MasterPasswordSalt == r.MasterPasswordSalt)));
    }

    [Theory]
    [BitAutoData]
    public async Task GetAccountRecoveryDetails_OmitsUsersTheCallerCannotRecover(
        Guid organizationId,
        OrganizationUserBulkRequestModel bulkRequestModel,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange: the caller may recover the first user but not the rest
        var organizationUsers = MockAccountRecoveryCandidates(sutProvider, organizationId, bulkRequestModel);
        foreach (var organizationUser in organizationUsers)
        {
            MockCanRecoverAccount(sutProvider, organizationUser, organizationUser == organizationUsers[0]);
        }

        // Act
        await sutProvider.Sut.GetAccountRecoveryDetails(organizationId, bulkRequestModel);

        // Assert: only the authorized user's id reaches the query that returns key material
        await sutProvider.GetDependency<IOrganizationUserRepository>().Received(1)
            .GetManyAccountRecoveryDetailsByOrganizationUserAsync(organizationId,
                Arg.Is<IEnumerable<Guid>>(ids => ids.SequenceEqual(new[] { organizationUsers[0].Id })));
    }

    [Theory]
    [BitAutoData]
    public async Task GetAccountRecoveryDetails_WhenNoUsersAuthorized_ReturnsEmptyWithoutQueryingDetails(
        Guid organizationId,
        OrganizationUserBulkRequestModel bulkRequestModel,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange
        var organizationUsers = MockAccountRecoveryCandidates(sutProvider, organizationId, bulkRequestModel);
        foreach (var organizationUser in organizationUsers)
        {
            MockCanRecoverAccount(sutProvider, organizationUser, false);
        }

        // Act
        var response = await sutProvider.Sut.GetAccountRecoveryDetails(organizationId, bulkRequestModel);

        // Assert
        Assert.Empty(response.Data);
        await sutProvider.GetDependency<IOrganizationUserRepository>().DidNotReceiveWithAnyArgs()
            .GetManyAccountRecoveryDetailsByOrganizationUserAsync(default, default);
    }

    [Theory]
    [BitAutoData]
    public async Task GetAccountRecoveryDetails_OmitsUsersFromAnotherOrganization(
        Guid organizationId,
        OrganizationUserBulkRequestModel bulkRequestModel,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange: every user is authorized, but they belong to a different organization than the route
        var organizationUsers = MockAccountRecoveryCandidates(sutProvider, organizationId, bulkRequestModel);
        foreach (var organizationUser in organizationUsers)
        {
            organizationUser.OrganizationId = Guid.NewGuid();
            MockCanRecoverAccount(sutProvider, organizationUser, true);
        }

        // Act
        var response = await sutProvider.Sut.GetAccountRecoveryDetails(organizationId, bulkRequestModel);

        // Assert
        Assert.Empty(response.Data);
        await sutProvider.GetDependency<IAuthorizationService>().DidNotReceiveWithAnyArgs()
            .AuthorizeAsync(default, default, default(IEnumerable<IAuthorizationRequirement>));
    }

    [Theory]
    [BitAutoData]
    public async Task GetResetPasswordDetails_WhenOrganizationUserNotFound_ThrowsNotFound(
        Guid orgId, Guid orgUserId,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange
        sutProvider.GetDependency<IOrganizationUserRepository>().GetByIdAsync(orgUserId).Returns((OrganizationUser)null);

        // Act & Assert
        await Assert.ThrowsAsync<NotFoundException>(() =>
            sutProvider.Sut.GetResetPasswordDetails(orgUserId, new Organization { Id = orgId }));
    }

    [Theory]
    [BitAutoData]
    public async Task GetResetPasswordDetails_WhenOrganizationIdMismatch_ThrowsNotFound(
        Guid orgId, Guid orgUserId, OrganizationUser organizationUser,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange
        organizationUser.OrganizationId = Guid.NewGuid(); // Different from the bound org
        organizationUser.UserId = Guid.NewGuid();
        sutProvider.GetDependency<IOrganizationUserRepository>().GetByIdAsync(orgUserId).Returns(organizationUser);

        // Act & Assert
        await Assert.ThrowsAsync<NotFoundException>(() =>
            sutProvider.Sut.GetResetPasswordDetails(orgUserId, new Organization { Id = orgId }));
    }

    [Theory]
    [BitAutoData]
    public async Task GetResetPasswordDetails_WhenUserIdIsNull_ThrowsNotFound(
        Guid orgId, Guid orgUserId, OrganizationUser organizationUser,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange
        organizationUser.OrganizationId = orgId;
        organizationUser.UserId = null;
        sutProvider.GetDependency<IOrganizationUserRepository>().GetByIdAsync(orgUserId).Returns(organizationUser);

        // Act & Assert
        await Assert.ThrowsAsync<NotFoundException>(() =>
            sutProvider.Sut.GetResetPasswordDetails(orgUserId, new Organization { Id = orgId }));
    }

    [Theory]
    [BitAutoData]
    public async Task GetResetPasswordDetails_WhenValid_ReturnsDetails(
        Guid orgId, Guid orgUserId, OrganizationUser organizationUser, User user, Organization org,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange
        org.Id = orgId;
        organizationUser.OrganizationId = org.Id;
        organizationUser.UserId = user.Id;
        sutProvider.GetDependency<IOrganizationUserRepository>().GetByIdAsync(orgUserId).Returns(organizationUser);
        sutProvider.GetDependency<IUserService>().GetUserByIdAsync(user.Id).Returns(user);
        MockCanRecoverAccount(sutProvider, organizationUser, true);

        // Act — org is passed directly via [BindOrganization]; the repository is no longer called
        var response = await sutProvider.Sut.GetResetPasswordDetails(orgUserId, org);

        // Assert
        Assert.Equal(organizationUser.Id, response.OrganizationUserId);
        Assert.Equal(user.Kdf, response.Kdf);
        Assert.Equal(user.KdfIterations, response.KdfIterations);
        Assert.Equal(org.PrivateKey, response.EncryptedPrivateKey);
        Assert.Equal(user.MasterPasswordSalt, response.MasterPasswordSalt);
    }

    [Theory]
    [BitAutoData]
    public async Task GetResetPasswordDetails_WithV2UpgradeToken_ReturnsV2UpgradeToken(
        Guid orgUserId, OrganizationUser organizationUser, User user, Organization org,
        string wrappedUserKey1, string wrappedUserKey2,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange
        organizationUser.OrganizationId = org.Id;
        organizationUser.UserId = user.Id;
        organizationUser.V2UpgradeToken = new V2UpgradeTokenData
        {
            WrappedUserKey1 = wrappedUserKey1,
            WrappedUserKey2 = wrappedUserKey2
        }.ToJson();
        sutProvider.GetDependency<IOrganizationUserRepository>().GetByIdAsync(orgUserId).Returns(organizationUser);
        sutProvider.GetDependency<IUserService>().GetUserByIdAsync(user.Id).Returns(user);
        MockCanRecoverAccount(sutProvider, organizationUser, true);

        // Act
        var response = await sutProvider.Sut.GetResetPasswordDetails(orgUserId, org);

        // Assert
        Assert.NotNull(response.V2UpgradeToken);
        Assert.Equal(wrappedUserKey1, response.V2UpgradeToken.WrappedUserKey1);
        Assert.Equal(wrappedUserKey2, response.V2UpgradeToken.WrappedUserKey2);
    }

    [Theory]
    [BitAutoData(true)]
    [BitAutoData(false)]
    public async Task GetResetPasswordDetails_FlagEnabled_ReturnsMembershipOfOtherOrganizations(
        bool isMemberOfOtherOrganization,
        Guid orgUserId, OrganizationUser organizationUser, User user, Organization org,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange
        organizationUser.OrganizationId = org.Id;
        organizationUser.UserId = user.Id;
        sutProvider.GetDependency<IOrganizationUserRepository>().GetByIdAsync(orgUserId).Returns(organizationUser);
        sutProvider.GetDependency<IUserService>().GetUserByIdAsync(user.Id).Returns(user);
        MockCanRecoverAccount(sutProvider, organizationUser, true);
        EnableMultiOrgCheck(sutProvider);

        MockMemberships(sutProvider, isMemberOfOtherOrganization
            ? [organizationUser, OtherMembership(user.Id, Guid.NewGuid(), OrganizationUserType.User)]
            : [organizationUser]);

        // Act
        var response = await sutProvider.Sut.GetResetPasswordDetails(orgUserId, org);

        // Assert
        Assert.Equal(isMemberOfOtherOrganization, response.IsMemberOfOtherOrganizations);
    }

    [Theory]
    [BitAutoData]
    public async Task GetResetPasswordDetails_FlagDisabled_DoesNotReturnMembershipOfOtherOrganizations(
        Guid orgUserId, OrganizationUser organizationUser, User user, Organization org,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange
        organizationUser.OrganizationId = org.Id;
        organizationUser.UserId = user.Id;
        sutProvider.GetDependency<IOrganizationUserRepository>().GetByIdAsync(orgUserId).Returns(organizationUser);
        sutProvider.GetDependency<IUserService>().GetUserByIdAsync(user.Id).Returns(user);
        MockCanRecoverAccount(sutProvider, organizationUser, true);

        // Act
        var response = await sutProvider.Sut.GetResetPasswordDetails(orgUserId, org);

        // Assert
        Assert.False(response.IsMemberOfOtherOrganizations);
        await sutProvider.GetDependency<IOrganizationUserRepository>().DidNotReceiveWithAnyArgs()
            .GetManyByManyUsersAsync(default);
    }

    [Theory]
    [BitAutoData]
    public async Task GetAccountRecoveryDetails_FlagDisabled_DoesNotReturnMembershipOfOtherOrganizations(
        Guid organizationId,
        OrganizationUserBulkRequestModel bulkRequestModel,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange
        MockRecoverableMembers(sutProvider, organizationId, bulkRequestModel);

        // Act
        var response = await sutProvider.Sut.GetAccountRecoveryDetails(organizationId, bulkRequestModel);

        // Assert
        Assert.NotEmpty(response.Data);
        Assert.All(response.Data, r => Assert.False(r.IsMemberOfOtherOrganizations));
        await sutProvider.GetDependency<IOrganizationUserRepository>().DidNotReceiveWithAnyArgs()
            .GetManyByManyUsersAsync(default);
    }

    [Theory]
    [BitAutoData]
    public async Task GetAccountRecoveryDetails_FlagEnabled_ReturnsMembershipOfOtherOrganizationsPerMember(
        Guid organizationId,
        OrganizationUserBulkRequestModel bulkRequestModel,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange
        bulkRequestModel.Ids = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];
        var members = MockRecoverableMembers(sutProvider, organizationId, bulkRequestModel);
        EnableMultiOrgCheck(sutProvider);

        var (noOtherOrganizations, memberElsewhere, ownerElsewhere) = (members[0], members[1], members[2]);
        MockMemberships(sutProvider, [
            .. members,
            OtherMembership(memberElsewhere.UserId!.Value, Guid.NewGuid(), OrganizationUserType.User),
            OtherMembership(ownerElsewhere.UserId!.Value, Guid.NewGuid(), OrganizationUserType.Owner),
        ]);

        // Act
        var response = await sutProvider.Sut.GetAccountRecoveryDetails(organizationId, bulkRequestModel);

        // Assert
        var isMemberByOrganizationUser = response.Data.ToDictionary(r => r.OrganizationUserId, r => r.IsMemberOfOtherOrganizations);
        Assert.False(isMemberByOrganizationUser[noOtherOrganizations.Id]);
        Assert.True(isMemberByOrganizationUser[memberElsewhere.Id]);
        Assert.True(isMemberByOrganizationUser[ownerElsewhere.Id]);
        await sutProvider.GetDependency<IOrganizationUserRepository>().Received(1)
            .GetManyByManyUsersAsync(Arg.Any<IEnumerable<Guid>>());
    }

    [Theory]
    [BitAutoData]
    public async Task GetResetPasswordDetails_WhenCallerCannotRecoverTargetUser_ThrowsNotFound(
        Guid orgId, Guid orgUserId, OrganizationUser organizationUser, User user, Organization org,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange: the caller passes the ManageAccountRecovery check but is not permitted to recover
        // this particular user, e.g. an Admin targeting an Owner, or anyone targeting a Provider member.
        org.Id = orgId;
        organizationUser.OrganizationId = org.Id;
        organizationUser.UserId = user.Id;
        sutProvider.GetDependency<IOrganizationUserRepository>().GetByIdAsync(orgUserId).Returns(organizationUser);
        sutProvider.GetDependency<IUserService>().GetUserByIdAsync(user.Id).Returns(user);
        MockCanRecoverAccount(sutProvider, organizationUser, false);

        // Act & Assert
        await Assert.ThrowsAsync<NotFoundException>(() => sutProvider.Sut.GetResetPasswordDetails(orgUserId, org));

        // The target user's key material must not be read at all
        await sutProvider.GetDependency<IUserService>().DidNotReceiveWithAnyArgs().GetUserByIdAsync(default(Guid));
    }

    private static void MockCanRecoverAccount(SutProvider<OrganizationUsersController> sutProvider,
        OrganizationUser organizationUser, bool authorized)
    {
        sutProvider.GetDependency<IAuthorizationService>()
            .AuthorizeAsync(
                Arg.Any<ClaimsPrincipal>(),
                organizationUser,
                Arg.Is<IEnumerable<IAuthorizationRequirement>>(x => x.SingleOrDefault() is RecoverAccountAuthorizationRequirement))
            .Returns(authorized ? AuthorizationResult.Success() : AuthorizationResult.Failed());
    }

    private static void EnableMultiOrgCheck(SutProvider<OrganizationUsersController> sutProvider) =>
        sutProvider.GetDependency<IFeatureService>().IsEnabled(FeatureFlagKeys.AccountRecoveryMultiOrgCheck).Returns(true);

    private static OrganizationUser OtherMembership(Guid userId, Guid organizationId, OrganizationUserType type) =>
        new()
        {
            Id = Guid.NewGuid(),
            OrganizationId = organizationId,
            UserId = userId,
            Type = type,
            Status = OrganizationUserStatusType.Confirmed,
        };

    private static void MockMemberships(SutProvider<OrganizationUsersController> sutProvider,
        params OrganizationUser[] memberships) =>
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetManyByManyUsersAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(memberships);

    private static List<OrganizationUser> MockRecoverableMembers(
        SutProvider<OrganizationUsersController> sutProvider, Guid organizationId,
        OrganizationUserBulkRequestModel bulkRequestModel)
    {
        var members = MockAccountRecoveryCandidates(sutProvider, organizationId, bulkRequestModel);
        foreach (var member in members)
        {
            MockCanRecoverAccount(sutProvider, member, true);
        }

        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetManyAccountRecoveryDetailsByOrganizationUserAsync(organizationId, Arg.Any<IEnumerable<Guid>>())
            .Returns(members.Select(m => new OrganizationUserResetPasswordDetails { OrganizationUserId = m.Id }).ToList());

        return members;
    }

    private static List<OrganizationUser> MockAccountRecoveryCandidates(
        SutProvider<OrganizationUsersController> sutProvider, Guid organizationId,
        OrganizationUserBulkRequestModel bulkRequestModel)
    {
        var organizationUsers = bulkRequestModel.Ids
            .Select(id => new OrganizationUser { Id = id, OrganizationId = organizationId, UserId = Guid.NewGuid() })
            .ToList();

        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetManyAsync(bulkRequestModel.Ids)
            .Returns(organizationUsers);

        return organizationUsers;
    }

    [Theory]
    [BitAutoData]
    public async Task DeleteAccount_WhenCurrentUserNotFound_ReturnsUnauthorizedResult(
        Guid orgId, Guid id, SutProvider<OrganizationUsersController> sutProvider)
    {
        sutProvider.GetDependency<IUserService>().GetProperUserId(default).ReturnsForAnyArgs((Guid?)null);

        var result = await sutProvider.Sut.DeleteAccount(orgId, id);

        Assert.IsType<UnauthorizedHttpResult>(result);
    }

    [Theory]
    [BitAutoData]
    public async Task BulkDeleteAccount_WhenCurrentUserNotFound_ThrowsUnauthorizedAccessException(
        Guid orgId, OrganizationUserBulkRequestModel model, SutProvider<OrganizationUsersController> sutProvider)
    {
        sutProvider.GetDependency<ICurrentContext>().ManageUsers(orgId).Returns(true);
        sutProvider.GetDependency<IUserService>().GetUserByPrincipalAsync(default).ReturnsForAnyArgs((User)null);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            sutProvider.Sut.BulkDeleteAccount(orgId, model));
    }

    private void GetMany_Setup(Guid orgId,
        ICollection<OrganizationUserUserDetails> organizationUsers,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        foreach (var orgUser in organizationUsers)
        {
            orgUser.Permissions = null;
        }

        sutProvider.GetDependency<IAuthorizationService>().AuthorizeAsync(
            user: Arg.Any<ClaimsPrincipal>(),
            resource: Arg.Any<Object>(),
            requirements: Arg.Any<IEnumerable<IAuthorizationRequirement>>())
            .Returns(AuthorizationResult.Success());

        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetManyDetailsByOrganizationAsync(orgId, Arg.Any<bool>(), Arg.Any<bool>())
            .Returns(organizationUsers);
    }

    [Theory]
    [BitAutoData]
    public async Task Accept_WithInvalidModelResetPasswordKey_ThrowsBadRequestException(Guid orgId, Guid orgUserId,
        OrganizationUserAcceptRequestModel model, User user, OrganizationUser organizationUser, SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange
        model.ResetPasswordKey = " ";
        organizationUser.OrganizationId = orgId;
        sutProvider.GetDependency<IOrganizationUserRepository>().GetByIdAsync(orgUserId).Returns(organizationUser);

        var userService = sutProvider.GetDependency<IUserService>();
        userService.GetUserByPrincipalAsync(default).ReturnsForAnyArgs(user);

        var policyRequirementQuery = sutProvider.GetDependency<IPolicyRequirementQuery>();

        var policyRequirement = new ResetPasswordPolicyRequirement([
            new PolicyDetails
            {
                OrganizationId = orgId,
                PolicyData = CoreHelpers.ClassToJsonData(new ResetPasswordDataModel { AutoEnrollEnabled = true })
            }
        ]);

        policyRequirementQuery.GetAsync<ResetPasswordPolicyRequirement>(user.Id).Returns(policyRequirement);

        // Act
        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
        sutProvider.Sut.Accept(orgId, orgUserId, model));

        // Assert
        await sutProvider.GetDependency<IAcceptOrgUserCommand>().Received(0)
            .AcceptOrgUserByEmailTokenAsync(orgUserId, user, model.Token, userService);
        await sutProvider.GetDependency<IUpdateUserResetPasswordEnrollmentCommand>().DidNotReceiveWithAnyArgs()
            .UpdateUserResetPasswordEnrollmentAsync(default, default, default, default, default);

        await userService.Received(1).GetUserByPrincipalAsync(default);

        Assert.Equal("Master Password reset is required, but not provided.", exception.Message);
    }

    [Theory]
    [BitAutoData]
    public async Task RecoverAccount_WhenAuthorizationFails_ReturnsBadRequest(
        Guid orgId, Guid orgUserId, OrganizationUserResetPasswordRequestModel model, OrganizationUser organizationUser,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        organizationUser.OrganizationId = orgId;
        sutProvider.GetDependency<IAuthorizationService>()
            .AuthorizeAsync(
                Arg.Any<ClaimsPrincipal>(),
                organizationUser,
                Arg.Is<IEnumerable<IAuthorizationRequirement>>(x => x.SingleOrDefault() is RecoverAccountAuthorizationRequirement))
            .Returns(AuthorizationResult.Failed());

        var result = await sutProvider.Sut.RecoverAccount(orgId, orgUserId, model, organizationUser);

        Assert.IsType<BadRequest<ErrorResponseModel>>(result);
    }

    [Theory]
    [BitAutoData]
    public async Task RecoverAccount_WhenRecoverAccountSucceeds_ReturnsNoContent(
        Guid orgId, Guid orgUserId, OrganizationUserResetPasswordRequestModel model, OrganizationUser organizationUser,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        organizationUser.OrganizationId = orgId;
        sutProvider.GetDependency<IAuthorizationService>()
            .AuthorizeAsync(
                Arg.Any<ClaimsPrincipal>(),
                organizationUser,
                Arg.Is<IEnumerable<IAuthorizationRequirement>>(x => x.SingleOrDefault() is RecoverAccountAuthorizationRequirement))
            .Returns(AuthorizationResult.Success());
        sutProvider.GetDependency<IAdminRecoverAccountCommand>()
            .RecoverAccountAsync(Arg.Any<RecoverAccountRequest>())
            .Returns(new None());

        var result = await sutProvider.Sut.RecoverAccount(orgId, orgUserId, model, organizationUser);

        Assert.IsType<NoContent>(result);
    }

    [Theory]
    [BitAutoData]
    public async Task RecoverAccount_WhenRecoverAccountFails_ReturnsBadRequest(
        Guid orgId, Guid orgUserId, OrganizationUserResetPasswordRequestModel model, OrganizationUser organizationUser,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        organizationUser.OrganizationId = orgId;
        sutProvider.GetDependency<IAuthorizationService>()
            .AuthorizeAsync(
                Arg.Any<ClaimsPrincipal>(),
                organizationUser,
                Arg.Is<IEnumerable<IAuthorizationRequirement>>(x => x.SingleOrDefault() is RecoverAccountAuthorizationRequirement))
            .Returns(AuthorizationResult.Success());
        sutProvider.GetDependency<IAdminRecoverAccountCommand>()
            .RecoverAccountAsync(Arg.Any<RecoverAccountRequest>())
            .Returns(new PasswordUpdateFailedError("Error message"));

        var result = await sutProvider.Sut.RecoverAccount(orgId, orgUserId, model, organizationUser);

        Assert.IsType<BadRequest<ErrorResponseModel>>(result);
    }

    [Theory]
    [BitAutoData]
    public async Task AutomaticallyConfirmOrganizationUserAsync_Success_ReturnsNoContent(
        Organization organization,
        Guid orgUserId,
        OrganizationUserConfirmRequestModel model,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange
        sutProvider.GetDependency<IBulkAutomaticallyConfirmOrganizationUsersCommand>()
            .RunAsync(Arg.Is<BulkAutomaticallyConfirmOrganizationUsersRequest>(r =>
                r.Organization == organization &&
                r.UsersToConfirm.Count == 1 &&
                r.UsersToConfirm[0].OrganizationUserId == orgUserId &&
                r.UsersToConfirm[0].Key == model.Key))
            .Returns(new List<BulkCommandResult> { new(orgUserId, new CommandResult(new None())) });

        // Act
        var result = await sutProvider.Sut.AutomaticallyConfirmOrganizationUserAsync(organization, orgUserId, model);

        // Assert
        Assert.IsType<NoContent>(result);
    }

    [Theory]
    [BitAutoData]
    public async Task AutomaticallyConfirmOrganizationUserAsync_NotFoundError_ReturnsNotFound(
        Organization organization,
        Guid orgUserId,
        OrganizationUserConfirmRequestModel model,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange
        var notFoundError = new OrganizationNotFound();
        sutProvider.GetDependency<IBulkAutomaticallyConfirmOrganizationUsersCommand>()
            .RunAsync(Arg.Any<BulkAutomaticallyConfirmOrganizationUsersRequest>())
            .Returns(new List<BulkCommandResult> { new(orgUserId, new CommandResult(notFoundError)) });

        // Act
        var result = await sutProvider.Sut.AutomaticallyConfirmOrganizationUserAsync(organization, orgUserId, model);

        // Assert
        var notFoundResult = Assert.IsType<NotFound<ErrorResponseModel>>(result);
        Assert.Equal(notFoundError.Message, notFoundResult.Value.Message);
    }

    [Theory]
    [BitAutoData]
    public async Task AutomaticallyConfirmOrganizationUserAsync_BadRequestError_ReturnsBadRequest(
        Organization organization,
        Guid orgUserId,
        OrganizationUserConfirmRequestModel model,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange
        var badRequestError = new UserIsNotAccepted();
        sutProvider.GetDependency<IBulkAutomaticallyConfirmOrganizationUsersCommand>()
            .RunAsync(Arg.Any<BulkAutomaticallyConfirmOrganizationUsersRequest>())
            .Returns(new List<BulkCommandResult> { new(orgUserId, new CommandResult(badRequestError)) });

        // Act
        var result = await sutProvider.Sut.AutomaticallyConfirmOrganizationUserAsync(organization, orgUserId, model);

        // Assert
        var badRequestResult = Assert.IsType<BadRequest<ErrorResponseModel>>(result);
        Assert.Equal(badRequestError.Message, badRequestResult.Value.Message);
    }

    [Theory]
    [BitAutoData]
    public async Task AutomaticallyConfirmOrganizationUserAsync_InternalError_ReturnsProblem(
        Organization organization,
        Guid orgUserId,
        OrganizationUserConfirmRequestModel model,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange
        var internalError = new FailedToWriteToEventLog();
        sutProvider.GetDependency<IBulkAutomaticallyConfirmOrganizationUsersCommand>()
            .RunAsync(Arg.Any<BulkAutomaticallyConfirmOrganizationUsersRequest>())
            .Returns(new List<BulkCommandResult> { new(orgUserId, new CommandResult(internalError)) });

        // Act
        var result = await sutProvider.Sut.AutomaticallyConfirmOrganizationUserAsync(organization, orgUserId, model);

        // Assert
        var problemResult = Assert.IsType<JsonHttpResult<ErrorResponseModel>>(result);
        Assert.Equal(StatusCodes.Status500InternalServerError, problemResult.StatusCode);
    }

    [Theory]
    [BitAutoData]
    public async Task BulkReinvite_UsesBulkResendOrganizationInvitesCommand(
        Guid organizationId,
        OrganizationUserBulkRequestModel bulkRequestModel,
        List<OrganizationUser> organizationUsers,
        Guid userId,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange
        sutProvider.GetDependency<ICurrentContext>().ManageUsers(organizationId).Returns(true);
        sutProvider.GetDependency<IUserService>().GetProperUserId(Arg.Any<ClaimsPrincipal>()).Returns(userId);

        var expectedResults = organizationUsers.Select(u => Tuple.Create(u, "")).ToList();
        sutProvider.GetDependency<IBulkResendOrganizationInvitesCommand>()
            .BulkResendInvitesAsync(organizationId, userId, bulkRequestModel.Ids)
            .Returns(expectedResults);

        // Act
        var response = await sutProvider.Sut.BulkReinvite(organizationId, bulkRequestModel);

        // Assert
        Assert.Equal(organizationUsers.Count, response.Data.Count());

        await sutProvider.GetDependency<IBulkResendOrganizationInvitesCommand>()
            .Received(1)
            .BulkResendInvitesAsync(organizationId, userId, bulkRequestModel.Ids);
    }

    [Theory, BitAutoData]
    public async Task ConfirmInviteLink_WithValidInput_ReturnsOk(
        User user,
        ConfirmOrganizationInviteLinkRequestModel model,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange
        model.ResetPasswordKeyContainedKeyId = _resetPasswordKeyContainedKeyId;
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);

        sutProvider.GetDependency<IConfirmOrganizationInviteLinkCommand>()
            .ConfirmAsync(Arg.Any<ConfirmOrganizationInviteLinkRequest>())
            .Returns(new None());

        // Act
        var result = await sutProvider.Sut.ConfirmInviteLink(model);

        // Assert
        Assert.IsType<Ok>(result);
        await sutProvider.GetDependency<IConfirmOrganizationInviteLinkCommand>()
            .Received(1)
            .ConfirmAsync(Arg.Is<ConfirmOrganizationInviteLinkRequest>(r =>
                r.Code == model.Code &&
                r.User == user &&
                r.OrgUserKey == model.OrgUserKey &&
                r.ResetPasswordKey == model.ResetPasswordKey &&
                Equals(r.ResetPasswordKeyContainedKeyId, KeyId.FromHexEncodedString(_resetPasswordKeyContainedKeyId)) &&
                r.DefaultUserCollectionName == model.DefaultUserCollectionName));
    }

    [Theory, BitAutoData]
    public async Task ConfirmInviteLink_WhenCommandReturnsError_ReturnsValidationProblem(
        User user,
        ConfirmOrganizationInviteLinkRequestModel model,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange
        model.ResetPasswordKeyContainedKeyId = _resetPasswordKeyContainedKeyId;
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);

        sutProvider.GetDependency<IConfirmOrganizationInviteLinkCommand>()
            .ConfirmAsync(Arg.Any<ConfirmOrganizationInviteLinkRequest>())
            .Returns(new EmailDomainNotAllowedError("Acme"));

        // Act
        var result = await sutProvider.Sut.ConfirmInviteLink(model);

        // Assert
        var problem = Assert.IsType<BitwardenValidationProblemResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
    }

    [Theory, BitAutoData]
    public async Task ConfirmInviteLink_WhenInviteLinkNotFound_Returns404ValidationProblem(
        User user,
        ConfirmOrganizationInviteLinkRequestModel model,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange
        model.ResetPasswordKeyContainedKeyId = _resetPasswordKeyContainedKeyId;
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);

        sutProvider.GetDependency<IConfirmOrganizationInviteLinkCommand>()
            .ConfirmAsync(Arg.Any<ConfirmOrganizationInviteLinkRequest>())
            .Returns(new InviteLinkNotFoundError());

        // Act
        var result = await sutProvider.Sut.ConfirmInviteLink(model);

        // Assert
        var problem = Assert.IsType<BitwardenValidationProblemResult>(result);
        Assert.Equal(StatusCodes.Status404NotFound, problem.StatusCode);
    }

    [Theory, BitAutoData]
    public async Task AcceptInviteLink_WithValidInput_ReturnsOk(
        User user,
        OrganizationUser organizationUser,
        AcceptOrganizationInviteLinkRequestModel model,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange
        model.ResetPasswordKeyContainedKeyId = _resetPasswordKeyContainedKeyId;
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);

        sutProvider.GetDependency<IAcceptOrganizationInviteLinkCommand>()
            .AcceptAsync(Arg.Any<AcceptOrganizationInviteLinkRequest>())
            .Returns(organizationUser);

        // Act
        var result = await sutProvider.Sut.AcceptInviteLink(model);

        // Assert
        Assert.IsType<Ok>(result);
        await sutProvider.GetDependency<IAcceptOrganizationInviteLinkCommand>()
            .Received(1)
            .AcceptAsync(Arg.Is<AcceptOrganizationInviteLinkRequest>(r =>
                r.OrganizationId == model.OrganizationId &&
                r.Code == model.Code &&
                r.User == user &&
                r.ResetPasswordKey == model.ResetPasswordKey &&
                Equals(r.ResetPasswordKeyContainedKeyId, KeyId.FromHexEncodedString(_resetPasswordKeyContainedKeyId))));
    }

    [Theory, BitAutoData]
    public async Task AcceptInviteLink_WhenCommandReturnsError_ReturnsValidationProblem(
        User user,
        AcceptOrganizationInviteLinkRequestModel model,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange
        model.ResetPasswordKeyContainedKeyId = _resetPasswordKeyContainedKeyId;
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);

        sutProvider.GetDependency<IAcceptOrganizationInviteLinkCommand>()
            .AcceptAsync(Arg.Any<AcceptOrganizationInviteLinkRequest>())
            .Returns(new EmailDomainNotAllowedError("Acme"));

        // Act
        var result = await sutProvider.Sut.AcceptInviteLink(model);

        // Assert
        var problem = Assert.IsType<BitwardenValidationProblemResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
    }

    [Theory, BitAutoData]
    public async Task AcceptInviteLink_WhenInviteLinkNotFound_Returns404ValidationProblem(
        User user,
        AcceptOrganizationInviteLinkRequestModel model,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange
        model.ResetPasswordKeyContainedKeyId = _resetPasswordKeyContainedKeyId;
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);

        sutProvider.GetDependency<IAcceptOrganizationInviteLinkCommand>()
            .AcceptAsync(Arg.Any<AcceptOrganizationInviteLinkRequest>())
            .Returns(new InviteLinkNotFoundError());

        // Act
        var result = await sutProvider.Sut.AcceptInviteLink(model);

        // Assert
        var problem = Assert.IsType<BitwardenValidationProblemResult>(result);
        Assert.Equal(StatusCodes.Status404NotFound, problem.StatusCode);
    }

    [Theory, BitAutoData]
    public async Task GetInvite_WhenQueryReturnsError_ReturnsValidationProblem(
        User user,
        GetOrganizationInviteRequestModel model,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);

        sutProvider.GetDependency<IGetOrganizationInviteQuery>()
            .GetInviteAsync(Arg.Any<GetOrganizationInviteRequest>())
            .Returns(new EmailDomainNotAllowedError("Acme"));

        // Act
        var result = await sutProvider.Sut.GetInvite(model);

        // Assert
        var problem = Assert.IsType<BitwardenValidationProblemResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, problem.StatusCode);
    }

    [Theory, BitAutoData]
    public async Task GetInvite_WhenInviteLinkNotFound_Returns404ValidationProblem(
        User user,
        GetOrganizationInviteRequestModel model,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns(user);

        sutProvider.GetDependency<IGetOrganizationInviteQuery>()
            .GetInviteAsync(Arg.Any<GetOrganizationInviteRequest>())
            .Returns(new InviteLinkNotFoundError());

        // Act
        var result = await sutProvider.Sut.GetInvite(model);

        // Assert
        var problem = Assert.IsType<BitwardenValidationProblemResult>(result);
        Assert.Equal(StatusCodes.Status404NotFound, problem.StatusCode);
    }

    [Theory, BitAutoData]
    public async Task ConfirmInviteLink_WhenUserNotFound_Throws(
        ConfirmOrganizationInviteLinkRequestModel model,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        // Arrange
        model.ResetPasswordKeyContainedKeyId = _resetPasswordKeyContainedKeyId;
        sutProvider.GetDependency<IUserService>()
            .GetUserByPrincipalAsync(Arg.Any<ClaimsPrincipal>())
            .Returns((User?)null);

        // Act & Assert
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => sutProvider.Sut.ConfirmInviteLink(model));
    }

    [Theory]
    [BitAutoData]
    public async Task Put_ReturnsNoContentOnSuccess(
        Organization organization, OrganizationUserUpdateRequestModel model, Guid userId,
        OrganizationUser organizationUser, SutProvider<OrganizationUsersController> sutProvider)
    {
        PutSetup(sutProvider, organization, organizationUser, userId);

        sutProvider.GetDependency<V2_UpdateUserCommand.IUpdateOrganizationUserCommand>()
            .UpdateUserAsync(Arg.Any<V2_UpdateUserCommand.UpdateOrganizationUserRequest>())
            .Returns(new CommandResult(new None()));

        var result = await sutProvider.Sut.Put(organization, organizationUser.Id, model);

        Assert.IsType<NoContent>(result);
        await sutProvider.GetDependency<V2_UpdateUserCommand.IUpdateOrganizationUserCommand>()
            .Received(1)
            .UpdateUserAsync(Arg.Any<V2_UpdateUserCommand.UpdateOrganizationUserRequest>());
    }

    [Theory]
    [BitAutoData]
    public async Task Put_PassesRequestedEmailToRequest(
        Organization organization, OrganizationUserUpdateRequestModel model, Guid userId,
        OrganizationUser organizationUser, SutProvider<OrganizationUsersController> sutProvider)
    {
        PutSetup(sutProvider, organization, organizationUser, userId);
        model.Email = "new@claimed.example.com";

        V2_UpdateUserCommand.UpdateOrganizationUserRequest captured = null;
        sutProvider.GetDependency<V2_UpdateUserCommand.IUpdateOrganizationUserCommand>()
            .UpdateUserAsync(Arg.Do<V2_UpdateUserCommand.UpdateOrganizationUserRequest>(r => captured = r))
            .Returns(new CommandResult(new None()));

        var result = await sutProvider.Sut.Put(organization, organizationUser.Id, model);

        Assert.IsType<NoContent>(result);
        Assert.NotNull(captured);
        Assert.Equal("new@claimed.example.com", captured.NewEmail);
    }

    [Theory]
    [BitAutoData]
    public async Task Put_WhenCommandFails_MapsErrorToStatus(
        Organization organization, OrganizationUserUpdateRequestModel model, Guid userId,
        OrganizationUser organizationUser, SutProvider<OrganizationUsersController> sutProvider)
    {
        PutSetup(sutProvider, organization, organizationUser, userId);

        sutProvider.GetDependency<V2_UpdateUserCommand.IUpdateOrganizationUserCommand>()
            .UpdateUserAsync(Arg.Any<V2_UpdateUserCommand.UpdateOrganizationUserRequest>())
            .Returns(new CommandResult(new V2_UpdateUserCommand.MustHaveConfirmedOwner()));

        var result = await sutProvider.Sut.Put(organization, organizationUser.Id, model);

        Assert.IsType<BadRequest<ErrorResponseModel>>(result);
    }

    [Theory]
    [BitAutoData]
    public async Task Put_ExcludesDefaultCollectionsFromPreservedAccess(
        Organization organization, OrganizationUserUpdateRequestModel model, Guid userId,
        OrganizationUser organizationUser, Guid sharedCollectionId, Guid defaultCollectionId,
        SutProvider<OrganizationUsersController> sutProvider)
    {
        PutSetup(sutProvider, organization, organizationUser, userId);

        // The client posts no collections; the user currently has access to a shared and a default collection.
        model.Collections = [];
        var currentAccess = new List<CollectionAccessSelection>
        {
            new() { Id = sharedCollectionId },
            new() { Id = defaultCollectionId }
        };
        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetByIdWithCollectionsAsync(organizationUser.Id)
            .Returns(new Tuple<OrganizationUser?, ICollection<CollectionAccessSelection>>(organizationUser, currentAccess));

        sutProvider.GetDependency<ICollectionRepository>()
            .GetManyByManyIdsAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new List<Collection>
            {
                new() { Id = sharedCollectionId, OrganizationId = organization.Id, Type = CollectionType.SharedCollection },
                new() { Id = defaultCollectionId, OrganizationId = organization.Id, Type = CollectionType.DefaultUserCollection }
            });

        // The saving user cannot ModifyUserAccess on the current collections, so they would be preserved as read-only.
        sutProvider.GetDependency<IAuthorizationService>()
            .AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<Collection>(),
                Arg.Any<IEnumerable<IAuthorizationRequirement>>())
            .Returns(AuthorizationResult.Failed());

        V2_UpdateUserCommand.UpdateOrganizationUserRequest captured = null;
        sutProvider.GetDependency<V2_UpdateUserCommand.IUpdateOrganizationUserCommand>()
            .UpdateUserAsync(Arg.Do<V2_UpdateUserCommand.UpdateOrganizationUserRequest>(r => captured = r))
            .Returns(new CommandResult(new None()));

        var result = await sutProvider.Sut.Put(organization, organizationUser.Id, model);

        Assert.IsType<NoContent>(result);
        Assert.NotNull(captured);
        // The default collection is dropped from the preserved set; the shared one is kept.
        Assert.Contains(captured.CollectionsToSave!, c => c.Id == sharedCollectionId);
        Assert.DoesNotContain(captured.CollectionsToSave, c => c.Id == defaultCollectionId);
    }

    private static void PutSetup(SutProvider<OrganizationUsersController> sutProvider, Organization organization,
        OrganizationUser organizationUser, Guid userId)
    {
        organizationUser.OrganizationId = organization.Id;
        organization.AllowAdminAccessToAllCollectionItems = true;

        sutProvider.GetDependency<IOrganizationUserRepository>()
            .GetByIdWithCollectionsAsync(organizationUser.Id)
            .Returns(new Tuple<OrganizationUser?, ICollection<CollectionAccessSelection>>(
                organizationUser, new List<CollectionAccessSelection>()));
        sutProvider.GetDependency<IUserService>().GetProperUserId(Arg.Any<ClaimsPrincipal>()).Returns(userId);
        sutProvider.GetDependency<ICollectionRepository>().GetManyByManyIdsAsync(Arg.Any<IEnumerable<Guid>>())
            .Returns(new List<Collection>());
        sutProvider.GetDependency<IAuthorizationService>()
            .AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object>(), Arg.Any<IEnumerable<IAuthorizationRequirement>>())
            .Returns(AuthorizationResult.Success());
    }
}
