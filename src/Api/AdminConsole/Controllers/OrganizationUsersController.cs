// FIXME: Update this file to be null safe and then delete the line below
// NOTE: This file is partially migrated to nullable reference types. Remove inline #nullable directives when addressing the FIXME.
#nullable disable

using System.Net;
using Bit.Api.AdminConsole.Attributes;
using Bit.Api.AdminConsole.Authorization;
using Bit.Api.AdminConsole.Authorization.Collections;
using Bit.Api.AdminConsole.Authorization.Requirements;
using Bit.Api.AdminConsole.Models.Request.Organizations;
using Bit.Api.AdminConsole.Models.Response.Organizations;
using Bit.Api.Models.Response;
using Bit.Core;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Models.Data;
using Bit.Core.AdminConsole.OrganizationFeatures.AccountRecovery;
using Bit.Core.AdminConsole.OrganizationFeatures.InviteLinks;
using Bit.Core.AdminConsole.OrganizationFeatures.InviteLinks.Interfaces;
using Bit.Core.AdminConsole.OrganizationFeatures.Organizations;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.AutoConfirmUser;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.BulkEnablePam;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.BulkEnableSecretsManager;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.DeleteClaimedAccount;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.GetOrganizationUserForUser;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.Interfaces;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.InviteUsers;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.RestoreUser.v1;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.SelfRevokeUser;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.StagedUsers;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.UpdateUserResetPasswordEnrollment;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.PolicyRequirements;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.AdminConsole.Utilities.v2;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Repositories;
using Bit.Core.Billing.Pricing;
using Bit.Core.Context;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.KeyManagement.Models.Data;
using Bit.Core.Models.Api;
using Bit.Core.Models.Business;
using Bit.Core.Models.Data;
using Bit.Core.Models.Data.Organizations.OrganizationUsers;
using Bit.Core.OrganizationFeatures.OrganizationSubscriptions.Interface;
using Bit.Core.OrganizationFeatures.OrganizationUsers.Interfaces;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Core.Settings;
using Bit.Core.Utilities;
using Bit.OrganizationAuthorization;
using Core.AdminConsole.OrganizationFeatures.OrganizationUsers.Interfaces;
using Core.AdminConsole.OrganizationFeatures.OrganizationUsers.Requests;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using V1_RevokeOrganizationUserCommand = Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.RevokeUser.v1.IRevokeOrganizationUserCommand;
using V2_BulkEnablePamCommand = Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.BulkEnablePam.v2;
using V2_RevokeOrganizationUserCommand = Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.RevokeUser.v2;
using V2_UpdateUserCommand = Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.UpdateUser.v2;

namespace Bit.Api.AdminConsole.Controllers;

[Route("organizations/{orgId}/users")]
[Authorize("Application")]
public class OrganizationUsersController : BaseAdminConsoleController
{
    private readonly IOrganizationRepository _organizationRepository;
    private readonly IOrganizationUserRepository _organizationUserRepository;
    private readonly IOrganizationService _organizationService;
    private readonly ICollectionRepository _collectionRepository;
    private readonly IGroupRepository _groupRepository;
    private readonly IUserService _userService;
    private readonly ICurrentContext _currentContext;
    private readonly ICountNewSmSeatsRequiredQuery _countNewSmSeatsRequiredQuery;
    private readonly IUpdateSecretsManagerSubscriptionCommand _updateSecretsManagerSubscriptionCommand;
    private readonly IAcceptOrgUserCommand _acceptOrgUserCommand;
    private readonly IAuthorizationService _authorizationService;
    private readonly ISsoConfigRepository _ssoConfigRepository;
    private readonly IOrganizationUserUserDetailsQuery _organizationUserUserDetailsQuery;
    private readonly IRemoveOrganizationUserCommand _removeOrganizationUserCommand;
    private readonly IDeleteClaimedOrganizationUserAccountCommand _deleteClaimedOrganizationUserAccountCommand;
    private readonly IGetOrganizationUsersClaimedStatusQuery _getOrganizationUsersClaimedStatusQuery;
    private readonly IPolicyRequirementQuery _policyRequirementQuery;
    private readonly IGetPendingAutoConfirmUsersQuery _getPendingAutoConfirmUsersQuery;
    private readonly IPricingClient _pricingClient;
    private readonly IResendOrganizationInviteCommand _resendOrganizationInviteCommand;
    private readonly IBulkResendOrganizationInvitesCommand _bulkResendOrganizationInvitesCommand;
    private readonly IBulkAutomaticallyConfirmOrganizationUsersCommand _bulkAutomaticallyConfirmOrganizationUsersCommand;
    private readonly IBulkEnablePamCommand _bulkEnablePamCommand;
    private readonly V2_BulkEnablePamCommand.IBulkEnablePamCommand _bulkEnablePamCommandVNext;
    private readonly IBulkEnableSecretsManagerCommand _bulkEnableSecretsManagerCommand;
    private readonly V2_RevokeOrganizationUserCommand.IRevokeOrganizationUserCommand _revokeOrganizationUserCommandVNext;
    private readonly IConfirmOrganizationUserCommand _confirmOrganizationUserCommand;
    private readonly IRestoreOrganizationUserCommand _restoreOrganizationUserCommand;
    private readonly IInitPendingOrganizationCommand _initPendingOrganizationCommand;
    private readonly V1_RevokeOrganizationUserCommand _revokeOrganizationUserCommand;
    private readonly IAdminRecoverAccountCommand _adminRecoverAccountCommand;
    private readonly ISelfRevokeOrganizationUserCommand _selfRevokeOrganizationUserCommand;
    private readonly IUpdateUserResetPasswordEnrollmentCommand _updateUserResetPasswordEnrollmentCommand;
    private readonly IAcceptOrganizationInviteLinkCommand _acceptOrganizationInviteLinkCommand;
    private readonly IConfirmOrganizationInviteLinkCommand _confirmOrganizationInviteLinkCommand;
    private readonly IGetOrganizationInviteQuery _getOrganizationInviteQuery;
    private readonly V2_UpdateUserCommand.IUpdateOrganizationUserCommand _updateOrganizationUserCommandVNext;
    private readonly IGetActingUserForOrganizationQuery _getActingUserForOrganizationQuery;
    private readonly IGlobalSettings _globalSettings;
    private readonly IInviteStagedOrganizationUsersCommand _inviteStagedOrganizationUsersCommand;
    private readonly Bitwarden.Server.Sdk.Features.IFeatureService _featureService;
    private readonly IGetOrganizationUserForUserQuery _getOrganizationUserForUserQuery;

    public OrganizationUsersController(IOrganizationRepository organizationRepository,
        IOrganizationUserRepository organizationUserRepository,
        IOrganizationService organizationService,
        ICollectionRepository collectionRepository,
        IGroupRepository groupRepository,
        IUserService userService,
        ICurrentContext currentContext,
        ICountNewSmSeatsRequiredQuery countNewSmSeatsRequiredQuery,
        IUpdateSecretsManagerSubscriptionCommand updateSecretsManagerSubscriptionCommand,
        IAcceptOrgUserCommand acceptOrgUserCommand,
        IAuthorizationService authorizationService,
        ISsoConfigRepository ssoConfigRepository,
        IOrganizationUserUserDetailsQuery organizationUserUserDetailsQuery,
        IRemoveOrganizationUserCommand removeOrganizationUserCommand,
        IDeleteClaimedOrganizationUserAccountCommand deleteClaimedOrganizationUserAccountCommand,
        IGetOrganizationUsersClaimedStatusQuery getOrganizationUsersClaimedStatusQuery,
        IPolicyRequirementQuery policyRequirementQuery,
        IPricingClient pricingClient,
        IConfirmOrganizationUserCommand confirmOrganizationUserCommand,
        IRestoreOrganizationUserCommand restoreOrganizationUserCommand,
        IInitPendingOrganizationCommand initPendingOrganizationCommand,
        V1_RevokeOrganizationUserCommand revokeOrganizationUserCommand,
        IResendOrganizationInviteCommand resendOrganizationInviteCommand,
        IBulkResendOrganizationInvitesCommand bulkResendOrganizationInvitesCommand,
        IAdminRecoverAccountCommand adminRecoverAccountCommand,
        IBulkAutomaticallyConfirmOrganizationUsersCommand bulkAutomaticallyConfirmOrganizationUsersCommand,
        IBulkEnablePamCommand bulkEnablePamCommand,
        V2_BulkEnablePamCommand.IBulkEnablePamCommand bulkEnablePamCommandVNext,
        IBulkEnableSecretsManagerCommand bulkEnableSecretsManagerCommand,
        V2_RevokeOrganizationUserCommand.IRevokeOrganizationUserCommand revokeOrganizationUserCommandVNext,
        ISelfRevokeOrganizationUserCommand selfRevokeOrganizationUserCommand,
        IUpdateUserResetPasswordEnrollmentCommand updateUserResetPasswordEnrollmentCommand,
        IGetPendingAutoConfirmUsersQuery getPendingAutoConfirmUsersQuery,
        IAcceptOrganizationInviteLinkCommand acceptOrganizationInviteLinkCommand,
        IConfirmOrganizationInviteLinkCommand confirmOrganizationInviteLinkCommand,
        IGetOrganizationInviteQuery getOrganizationInviteQuery,
        V2_UpdateUserCommand.IUpdateOrganizationUserCommand updateOrganizationUserCommandVNext,
        IGetActingUserForOrganizationQuery getActingUserForOrganizationQuery,
        IGlobalSettings globalSettings,
        IInviteStagedOrganizationUsersCommand inviteStagedOrganizationUsersCommand,
        Bitwarden.Server.Sdk.Features.IFeatureService featureService,
        IGetOrganizationUserForUserQuery getOrganizationUserForUserQuery)
    {
        _organizationRepository = organizationRepository;
        _organizationUserRepository = organizationUserRepository;
        _organizationService = organizationService;
        _collectionRepository = collectionRepository;
        _groupRepository = groupRepository;
        _userService = userService;
        _currentContext = currentContext;
        _countNewSmSeatsRequiredQuery = countNewSmSeatsRequiredQuery;
        _updateSecretsManagerSubscriptionCommand = updateSecretsManagerSubscriptionCommand;
        _acceptOrgUserCommand = acceptOrgUserCommand;
        _authorizationService = authorizationService;
        _ssoConfigRepository = ssoConfigRepository;
        _organizationUserUserDetailsQuery = organizationUserUserDetailsQuery;
        _removeOrganizationUserCommand = removeOrganizationUserCommand;
        _deleteClaimedOrganizationUserAccountCommand = deleteClaimedOrganizationUserAccountCommand;
        _getOrganizationUsersClaimedStatusQuery = getOrganizationUsersClaimedStatusQuery;
        _policyRequirementQuery = policyRequirementQuery;
        _getPendingAutoConfirmUsersQuery = getPendingAutoConfirmUsersQuery;
        _pricingClient = pricingClient;
        _resendOrganizationInviteCommand = resendOrganizationInviteCommand;
        _bulkResendOrganizationInvitesCommand = bulkResendOrganizationInvitesCommand;
        _bulkAutomaticallyConfirmOrganizationUsersCommand = bulkAutomaticallyConfirmOrganizationUsersCommand;
        _bulkEnablePamCommand = bulkEnablePamCommand;
        _bulkEnablePamCommandVNext = bulkEnablePamCommandVNext;
        _bulkEnableSecretsManagerCommand = bulkEnableSecretsManagerCommand;
        _revokeOrganizationUserCommandVNext = revokeOrganizationUserCommandVNext;
        _confirmOrganizationUserCommand = confirmOrganizationUserCommand;
        _restoreOrganizationUserCommand = restoreOrganizationUserCommand;
        _initPendingOrganizationCommand = initPendingOrganizationCommand;
        _revokeOrganizationUserCommand = revokeOrganizationUserCommand;
        _adminRecoverAccountCommand = adminRecoverAccountCommand;
        _selfRevokeOrganizationUserCommand = selfRevokeOrganizationUserCommand;
        _updateUserResetPasswordEnrollmentCommand = updateUserResetPasswordEnrollmentCommand;
        _acceptOrganizationInviteLinkCommand = acceptOrganizationInviteLinkCommand;
        _confirmOrganizationInviteLinkCommand = confirmOrganizationInviteLinkCommand;
        _getOrganizationInviteQuery = getOrganizationInviteQuery;
        _updateOrganizationUserCommandVNext = updateOrganizationUserCommandVNext;
        _getActingUserForOrganizationQuery = getActingUserForOrganizationQuery;
        _globalSettings = globalSettings;
        _inviteStagedOrganizationUsersCommand = inviteStagedOrganizationUsersCommand;
        _featureService = featureService;
        _getOrganizationUserForUserQuery = getOrganizationUserForUserQuery;
    }

    [HttpGet("{id}")]
    [Authorize<ManageUsersRequirement>]
    public async Task<OrganizationUserDetailsResponseModel> Get([FromRoute] Guid orgId, Guid id, bool includeGroups = false)
    {
        var (organizationUser, collections) = await _organizationUserRepository.GetDetailsByIdWithSharedCollectionsAsync(id);
        if (organizationUser == null || organizationUser.OrganizationId != orgId)
        {
            throw new NotFoundException();
        }

        var claimedByOrganizationStatus = await GetClaimedByOrganizationStatusAsync(
            organizationUser.OrganizationId,
            [organizationUser.Id]);

        var response = new OrganizationUserDetailsResponseModel(organizationUser, claimedByOrganizationStatus[organizationUser.Id], collections);

        if (includeGroups)
        {
            response.Groups = await _groupRepository.GetManyIdsByUserIdAsync(organizationUser.Id);
        }

        return response;
    }

    /// <summary>
    /// Returns a set of basic information about all members of the organization. This is available to all members
    /// of the organization, since a broad range of features across the app depend on basic member lookups
    /// (collection management, group management, event logs, sponsorship, etc.) that are not specific to any one
    /// permission. For this reason, it contains as little information as possible and no cryptographic keys or
    /// other sensitive data.
    /// </summary>
    /// <param name="orgId">Organization identifier</param>
    /// <returns>List of users for the organization.</returns>
    [HttpGet("mini-details")]
    [Authorize<MemberOrProviderRequirement>]
    public async Task<ListResponseModel<OrganizationUserUserMiniDetailsResponseModel>> GetMiniDetails([FromRoute] Guid orgId)
    {
        var organizationUserUserDetails = await _organizationUserRepository.GetManyDetailsByOrganizationAsync(orgId);
        return new ListResponseModel<OrganizationUserUserMiniDetailsResponseModel>(
            organizationUserUserDetails.Select(ou => new OrganizationUserUserMiniDetailsResponseModel(ou)));
    }

    /// <summary>
    /// Returns the member details that organization reports need, such as the Member Access Report and Access
    /// Intelligence. This is available to users who can access reports, including Custom users with the Access
    /// Reports permission who cannot manage users. It is separate from <see cref="GetAll"/> so that reports do not
    /// depend on the Members page rules, and it returns only the fields the reports read.
    /// </summary>
    /// <param name="orgId">Organization identifier</param>
    /// <returns>List of users for the organization, with their group IDs.</returns>
    [HttpGet("report-details")]
    [Authorize<AccessReportsRequirement>]
    public async Task<Bit.HttpExtensions.ListResponseModel<OrganizationUserReportDetailsResponseModel>> GetReportDetails([FromRoute] Guid orgId)
    {
        var request = new OrganizationUserUserDetailsQueryRequest
        {
            OrganizationId = orgId,
            IncludeGroups = true,
            IncludeCollections = false
        };

        var results = await _organizationUserUserDetailsQuery.Get(request);
        return new Bit.HttpExtensions.ListResponseModel<OrganizationUserReportDetailsResponseModel>(
            results.Select(result => new OrganizationUserReportDetailsResponseModel(result)));
    }

    [HttpGet("")]
    public async Task<ListResponseModel<OrganizationUserUserDetailsResponseModel>> GetAll([FromRoute] Guid orgId, bool includeGroups = false, bool includeCollections = false)
    {
        var request = new OrganizationUserUserDetailsQueryRequest
        {
            OrganizationId = orgId,
            IncludeGroups = includeGroups,
            IncludeCollections = includeCollections
        };

        if ((await _authorizationService.AuthorizeAsync(User, new ManageUsersRequirement())).Succeeded)
        {
            return GetResultListResponseModel(await _organizationUserUserDetailsQuery.Get(request));
        }

        if ((await _authorizationService.AuthorizeAsync(User, new ManageAccountRecoveryRequirement())).Succeeded)
        {
            return GetResultListResponseModel(await _organizationUserUserDetailsQuery.GetAccountRecoveryEnrolledUsers(request));
        }

        throw new NotFoundException();
    }

    private ListResponseModel<OrganizationUserUserDetailsResponseModel> GetResultListResponseModel(IEnumerable<(OrganizationUserUserDetails OrgUser,
                bool TwoFactorEnabled, bool ClaimedByOrganization)> results)
    {
        return new ListResponseModel<OrganizationUserUserDetailsResponseModel>(results
            .Select(result => new OrganizationUserUserDetailsResponseModel(result))
            .ToList());
    }

    [HttpGet("{id}/reset-password-details")]
    [Authorize<ManageAccountRecoveryRequirement>]
    public async Task<OrganizationUserResetPasswordDetailsResponseModel> GetResetPasswordDetails(Guid id,
        [BindOrganization] Organization organization)
    {
        var organizationUser = await _organizationUserRepository.GetByIdAsync(id);
        if (organizationUser is null || organizationUser.OrganizationId != organization.Id || organizationUser.UserId is null)
        {
            throw new NotFoundException();
        }

        if (!await CanRecoverAccountAsync(organizationUser))
        {
            throw new NotFoundException();
        }

        // Retrieve data necessary for response (KDF, KDF Iterations, ResetPasswordKey)
        // TODO Reset Password - Revisit this and create SPROC to reduce DB calls
        var user = await _userService.GetUserByIdAsync(organizationUser.UserId.Value);
        if (user == null)
        {
            throw new NotFoundException();
        }

        var memberUserIds = _featureService.IsEnabled(FeatureFlagKeys.AccountRecoveryMultiOrgCheck)
            ? await GetMembersOfOtherOrganizationsAsync(organization.Id, [user.Id])
            : [];

        return new OrganizationUserResetPasswordDetailsResponseModel(
            new OrganizationUserResetPasswordDetails(organizationUser, user, organization))
        {
            IsMemberOfOtherOrganizations = memberUserIds.Contains(user.Id),
        };
    }

    [HttpPost("account-recovery-details")]
    [Authorize<ManageAccountRecoveryRequirement>]
    public async Task<ListResponseModel<OrganizationUserResetPasswordDetailsResponseModel>> GetAccountRecoveryDetails([FromRoute] Guid orgId, [FromBody] OrganizationUserBulkRequestModel model)
    {
        var organizationUsers = await _organizationUserRepository.GetManyAsync(model.Ids);
        var authorizedIds = new List<Guid>();
        foreach (var organizationUser in organizationUsers.Where(organizationUser => organizationUser.OrganizationId == orgId))
        {
            if (await CanRecoverAccountAsync(organizationUser))
            {
                authorizedIds.Add(organizationUser.Id);
            }
        }

        if (authorizedIds.Count == 0)
        {
            return new ListResponseModel<OrganizationUserResetPasswordDetailsResponseModel>([]);
        }

        var details = await _organizationUserRepository.GetManyAccountRecoveryDetailsByOrganizationUserAsync(orgId, authorizedIds);
        var userIdsByOrganizationUserId = organizationUsers
            .Where(ou => ou.UserId.HasValue && authorizedIds.Contains(ou.Id))
            .ToDictionary(ou => ou.Id, ou => ou.UserId!.Value);
        var memberUserIds = _featureService.IsEnabled(FeatureFlagKeys.AccountRecoveryMultiOrgCheck)
            ? await GetMembersOfOtherOrganizationsAsync(orgId, userIdsByOrganizationUserId.Values)
            : [];

        return new ListResponseModel<OrganizationUserResetPasswordDetailsResponseModel>(details.Select(memberDetails =>
            new OrganizationUserResetPasswordDetailsResponseModel(memberDetails)
            {
                IsMemberOfOtherOrganizations =
                    userIdsByOrganizationUserId.TryGetValue(memberDetails.OrganizationUserId, out var userId) &&
                    memberUserIds.Contains(userId),
            }));
    }

    /// <summary>
    /// Return user IDs for users who are members of organizations other than <paramref name="recoveringOrganizationId"/>.
    /// </summary>
    private async Task<HashSet<Guid>> GetMembersOfOtherOrganizationsAsync(
        Guid recoveringOrganizationId, ICollection<Guid> userIds)
    {
        if (userIds.Count == 0)
        {
            return [];
        }

        return (await _organizationUserRepository.GetManyByManyUsersAsync(userIds))
            .Where(ou => ou.OrganizationId != recoveringOrganizationId)
            .Select(ou => ou.UserId!.Value)
            .ToHashSet();
    }

    private async Task<bool> CanRecoverAccountAsync(OrganizationUser organizationUser) =>
        (await _authorizationService.AuthorizeAsync(
            User, organizationUser, new RecoverAccountAuthorizationRequirement())).Succeeded;

    [HttpPost("invite")]
    [Authorize<ManageUsersRequirement>]
    public async Task Invite([FromRoute] Guid orgId, [FromBody] OrganizationUserInviteRequestModel model)
    {
        // Check the user has permission to grant access to the collections for the new user
        if (model.Collections?.Any() == true)
        {
            var collections = await _collectionRepository.GetManyByManyIdsAsync(model.Collections.Select(a => a.Id));
            var authorized =
                (await _authorizationService.AuthorizeAsync(User, collections, BulkCollectionOperations.ModifyUserAccess))
                .Succeeded;
            if (!authorized)
            {
                throw new NotFoundException();
            }
        }

        var userId = _userService.GetProperUserId(User);
        await _organizationService.InviteUsersAsync(orgId, userId.Value, systemUser: null,
            [(new OrganizationUserInvite(model.ToData()), null)]);
    }

    [HttpPost("reinvite")]
    [Authorize<ManageUsersRequirement>]
    public async Task<ListResponseModel<OrganizationUserBulkResponseModel>> BulkReinvite([FromRoute] Guid orgId, [FromBody] OrganizationUserBulkRequestModel model)
    {
        var userId = _userService.GetProperUserId(User);

        IEnumerable<Tuple<Core.Entities.OrganizationUser, string>> result;
        result = await _bulkResendOrganizationInvitesCommand.BulkResendInvitesAsync(orgId, userId.Value, model.Ids);

        return new ListResponseModel<OrganizationUserBulkResponseModel>(
            result.Select(t => new OrganizationUserBulkResponseModel(t.Item1.Id, t.Item2)));
    }

    [HttpPost("{id}/reinvite")]
    [Authorize<ManageUsersRequirement>]
    public async Task Reinvite([FromRoute] Guid orgId, Guid id)
    {
        var userId = _userService.GetProperUserId(User);
        await _resendOrganizationInviteCommand.ResendInviteAsync(orgId, userId.Value, id);
    }

    /// <summary>
    /// Invites members who are currently in Staged status, without changing their access.
    /// </summary>
    /// <remarks>
    /// Backs the members-grid "Send invite" row action. Configuring role, collections, or groups while inviting
    /// goes through <see cref="Invite"/> instead, which is email-keyed because a staged member cannot be told
    /// apart from a new one by email alone.
    /// </remarks>
    [HttpPost("send-invite")]
    [Authorize<ManageUsersRequirement>]
    [ProducesResponseType(typeof(ListResponseModel<OrganizationUserBulkResponseModel>), (int)HttpStatusCode.OK)]
    public async Task<IResult> SendInviteToStagedUsers([FromRoute] Guid orgId,
        [FromBody] OrganizationUserBulkRequestModel model)
    {
        var userId = _userService.GetProperUserId(User);

        var result = await _inviteStagedOrganizationUsersCommand.RunAsync(new InviteStagedOrganizationUsersRequest
        {
            OrganizationId = orgId,
            OrganizationUserIds = model.Ids,
            PerformedBy = userId!.Value
        });

        return Handle(result, results => TypedResults.Ok(
            new ListResponseModel<OrganizationUserBulkResponseModel>(results.Select(r =>
                new OrganizationUserBulkResponseModel(r.Id, r.Result.Match(
                    error => error.Message,
                    _ => string.Empty))))));
    }

    [HttpPost("{organizationUserId}/accept-init")]
    public async Task<IResult> AcceptInit([FromRoute] Guid orgId, Guid organizationUserId, [FromBody] OrganizationUserAcceptInitRequestModel model)
    {
        var user = await _userService.GetUserByPrincipalAsync(User);
        if (user == null)
        {
            throw new UnauthorizedAccessException();
        }

        var request = new InitPendingOrganizationRequest
        {
            User = user,
            OrganizationId = orgId,
            OrganizationUserId = organizationUserId,
            OrganizationKeys = model.Keys.ToPublicKeyEncryptionKeyPairData(),
            CollectionName = model.CollectionName,
            EmailToken = model.Token,
            EncryptedOrganizationSymmetricKey = model.Key
        };

        var result = await _initPendingOrganizationCommand.InitPendingOrganizationAsync(request);

        return Handle(result);
    }

    [HttpPost("{organizationUserId}/accept")]
    public async Task Accept([FromRoute] Guid orgId, Guid organizationUserId, [FromBody] OrganizationUserAcceptRequestModel model)
    {
        var user = await _userService.GetUserByPrincipalAsync(User);
        if (user == null)
        {
            throw new UnauthorizedAccessException();
        }

        var organizationUser = await _organizationUserRepository.GetByIdAsync(organizationUserId);
        if (organizationUser == null || organizationUser.OrganizationId != orgId)
        {
            throw new NotFoundException("Organization user mismatch");
        }

        var autoEnrollEnabled = (await _policyRequirementQuery.GetAsync<ResetPasswordPolicyRequirement>(user.Id))
            .AutoEnrollEnabled(orgId);

        if (autoEnrollEnabled && !OrganizationUser.IsValidResetPasswordKey(model.ResetPasswordKey))
        {
            throw new BadRequestException("Master Password reset is required, but not provided.");
        }

        var resetPasswordKeyContainedKeyId = KeyId.FromHexEncodedString(model.ResetPasswordKeyContainedKeyId);

        // Checked before the invite is accepted, so a rejected enrollment leaves nothing written
        if (autoEnrollEnabled && resetPasswordKeyContainedKeyId is not null)
        {
            var currentUserKeyId = user.GetUserKeyId();
            if (currentUserKeyId is not null && !currentUserKeyId.Equals(resetPasswordKeyContainedKeyId))
            {
                throw new ResetPasswordKeyUserKeyNotCurrentException();
            }
        }

        await _acceptOrgUserCommand.AcceptOrgUserByEmailTokenAsync(organizationUserId, user, model.Token, _userService);

        if (autoEnrollEnabled)
        {
            await _updateUserResetPasswordEnrollmentCommand.UpdateUserResetPasswordEnrollmentAsync(orgId, user.Id,
                model.ResetPasswordKey, resetPasswordKeyContainedKeyId, user.Id);
        }
    }

    [HttpPost("{id}/confirm")]
    [Authorize<ManageUsersRequirement>]
    public async Task Confirm([FromRoute] Guid orgId, Guid id, [FromBody] OrganizationUserConfirmRequestModel model)
    {
        var userId = _userService.GetProperUserId(User);
        _ = await _confirmOrganizationUserCommand.ConfirmUserAsync(orgId, id, model.Key, userId.Value, model.DefaultUserCollectionName);
    }

    [HttpPost("confirm")]
    [Authorize<ManageUsersRequirement>]
    public async Task<ListResponseModel<OrganizationUserBulkResponseModel>> BulkConfirm([FromRoute] Guid orgId,
        [FromBody] OrganizationUserBulkConfirmRequestModel model)
    {
        var userId = _userService.GetProperUserId(User);
        var results = await _confirmOrganizationUserCommand.ConfirmUsersAsync(orgId, model.ToDictionary(), userId.Value, model.DefaultUserCollectionName);

        return new ListResponseModel<OrganizationUserBulkResponseModel>(results.Select(r =>
            new OrganizationUserBulkResponseModel(r.Item1.Id, r.Item2)));
    }

    [HttpPost("public-keys")]
    [Authorize<ManageUsersRequirement>]
    public async Task<ListResponseModel<OrganizationUserPublicKeyResponseModel>> UserPublicKeys([FromRoute] Guid orgId, [FromBody] OrganizationUserBulkRequestModel model)
    {
        var result = await _organizationUserRepository.GetManyPublicKeysByOrganizationUserAsync(orgId, model.Ids);
        var responses = result.Select(r => new OrganizationUserPublicKeyResponseModel(r.Id, r.UserId, r.PublicKey)).ToList();
        return new ListResponseModel<OrganizationUserPublicKeyResponseModel>(responses);
    }

    [HttpPut("{id}")]
    [Authorize<ManageUsersRequirement>]
    public async Task<IResult> Put([BindOrganization] Organization organization, Guid id, [FromBody] OrganizationUserUpdateRequestModel model)
    {
        var (organizationUser, currentAccess) = await _organizationUserRepository.GetByIdWithCollectionsAsync(id);

        if (organizationUser == null || organizationUser.OrganizationId != organization.Id)
        {
            throw new NotFoundException();
        }

        var userId = _userService.GetProperUserId(User)!.Value;
        var editingSelf = userId == organizationUser.UserId;

        // Authorization check:
        // If admins are not allowed access to all collections, you cannot add yourself to a group.
        // No error is thrown for this, we just don't update groups.
        var groupsToSave = editingSelf && !organization.AllowAdminAccessToAllCollectionItems
            ? null
            : model.Groups;

        var collectionAccessToSave = await GetAuthorizedCollectionsToSaveAsync(model, currentAccess, editingSelf, organization);

        var request = new V2_UpdateUserCommand.UpdateOrganizationUserRequest(
            organizationUser,
            organization,
            model.Type!.Value,
            model.Permissions,
            model.AccessSecretsManager,
            model.AccessPam,
            collectionAccessToSave,
            groupsToSave,
            model.Email,
            model.Name,
            model.DefaultUserCollectionName,
            await _getActingUserForOrganizationQuery.GetActingUserAsync(userId, organization.Id));

        var result = await _updateOrganizationUserCommandVNext.UpdateUserAsync(request);
        return Handle(result);
    }

    /// <summary>
    /// Resolves the collection access to persist for an organization user update, enforcing the saving user's
    /// authorization over the affected collections.
    /// </summary>
    private async Task<List<CollectionAccessSelection>> GetAuthorizedCollectionsToSaveAsync(OrganizationUserUpdateRequestModel model, ICollection<CollectionAccessSelection> currentAccess, bool editingSelf, Organization organization)
    {
        // A self-editing user can't add themselves to collections they don't already have access to,
        // unless admins can access all collections.
        var currentAccessIds = currentAccess.Select(c => c.Id).ToHashSet();
        if (editingSelf &&
            !organization.AllowAdminAccessToAllCollectionItems &&
            model.Collections.Any(c => !currentAccessIds.Contains(c.Id)))
        {
            throw new BadRequestException("You cannot add yourself to a collection.");
        }

        // Authorization check:
        // You must have authorization to ModifyUserAccess for all collections being saved.
        var postedCollections = await _collectionRepository.GetManyByManyIdsAsync(model.Collections.Select(c => c.Id));
        var collectionsToAuthorize = postedCollections
            .Where(c => c.Type != CollectionType.DefaultUserCollection)
            .ToList();
        if (collectionsToAuthorize.Count != 0 &&
            !(await _authorizationService.AuthorizeAsync(User, collectionsToAuthorize, BulkCollectionOperations.ModifyUserAccess)).Succeeded)
        {
            throw new NotFoundException();
        }

        // Preserve the target's current collections the saving user can't edit, so they aren't overwritten.
        var currentCollections = await _collectionRepository.GetManyByManyIdsAsync(currentAccess.Select(cas => cas.Id));

        var readonlyCollectionIds = new HashSet<Guid>();

        foreach (var collection in currentCollections)
        {
            if (!(await _authorizationService.AuthorizeAsync(User, collection, BulkCollectionOperations.ModifyUserAccess)).Succeeded)
            {
                readonlyCollectionIds.Add(collection.Id);
            }
        }

        var defaultCollectionIds = postedCollections
            .Concat(currentCollections)
            .Where(c => c.Type == CollectionType.DefaultUserCollection)
            .Select(c => c.Id)
            .ToHashSet();

        var editedCollectionAccess = model.Collections.Select(c => c.ToSelectionReadOnly());

        var readonlyCollectionAccess = currentAccess.Where(ca => readonlyCollectionIds.Contains(ca.Id));

        var collectionAccessToSave = editedCollectionAccess
            .Concat(readonlyCollectionAccess)
            .Where(ac => !defaultCollectionIds.Contains(ac.Id)) // Remove default collections
            .ToList();

        return collectionAccessToSave;
    }

    [HttpPut("{userId}/reset-password-enrollment")]
    public async Task PutResetPasswordEnrollment([FromRoute] Guid orgId, Guid userId, [FromBody] OrganizationUserResetPasswordEnrollmentRequestModel model)
    {
        var user = await _userService.GetUserByPrincipalAsync(User);
        if (user == null)
        {
            throw new UnauthorizedAccessException();
        }

        var ssoConfig = await _ssoConfigRepository.GetByOrganizationIdAsync(orgId);
        var isTdeEnrollment = ssoConfig != null && ssoConfig.Enabled && ssoConfig.GetData().MemberDecryptionType == MemberDecryptionType.TrustedDeviceEncryption;
        if (!isTdeEnrollment && OrganizationUser.IsValidResetPasswordKey(model.ResetPasswordKey) && !await _userService.VerifySecretAsync(user, model.MasterPasswordHash))
        {
            throw new BadRequestException("Incorrect password");
        }

        var callingUserId = user.Id;
        await _updateUserResetPasswordEnrollmentCommand.UpdateUserResetPasswordEnrollmentAsync(orgId, userId,
            model.ResetPasswordKey, KeyId.FromHexEncodedString(model.ResetPasswordKeyContainedKeyId), callingUserId);

        var orgUser = await _getOrganizationUserForUserQuery.GetAsync(orgId, user);
        if (orgUser.Status == OrganizationUserStatusType.Invited)
        {
            await _acceptOrgUserCommand.AcceptOrgUserByOrgIdAsync(orgId, user, _userService);
        }
    }

#nullable enable
    [HttpPut("{id}/recover-account")]
    [Authorize<ManageAccountRecoveryRequirement>]
    public async Task<IResult> RecoverAccount([FromRoute] Guid orgId, Guid id, [FromBody] OrganizationUserResetPasswordRequestModel model,
        [InjectOrganizationUser] OrganizationUser targetOrganizationUser)
    {

        var authorizationResult = await _authorizationService.AuthorizeAsync(User, targetOrganizationUser, new RecoverAccountAuthorizationRequirement());
        if (!authorizationResult.Succeeded)
        {
            // Return an informative error to show in the UI.
            // The Authorize attribute already prevents enumeration by users outside the organization, so this can be specific.
            var failureReason = authorizationResult.Failure?.FailureReasons.FirstOrDefault()?.Message ?? RecoverAccountAuthorizationHandler.FailureReason;
            // This should be a 403 Forbidden, but that causes a logout on our client apps so we're using 400 Bad Request instead
            return TypedResults.BadRequest(new ErrorResponseModel(failureReason));
        }

        var commandRequest = model.ToCommandRequest(orgId, targetOrganizationUser);
        return Handle(await _adminRecoverAccountCommand.RecoverAccountAsync(commandRequest));
    }
#nullable disable

    [HttpDelete("{id}")]
    [Authorize<ManageUsersRequirement>]
    public async Task Remove([FromRoute] Guid orgId, Guid id)
    {
        var userId = _userService.GetProperUserId(User);
        await _removeOrganizationUserCommand.RemoveUserAsync(orgId, id, userId.Value);
    }

    [HttpDelete("")]
    [Authorize<ManageUsersRequirement>]
    public async Task<ListResponseModel<OrganizationUserBulkResponseModel>> BulkRemove([FromRoute] Guid orgId, [FromBody] OrganizationUserBulkRequestModel model)
    {
        var userId = _userService.GetProperUserId(User);
        var result = await _removeOrganizationUserCommand.RemoveUsersAsync(orgId, model.Ids, userId.Value);
        return new ListResponseModel<OrganizationUserBulkResponseModel>(result.Select(r =>
            new OrganizationUserBulkResponseModel(r.OrganizationUserId, r.ErrorMessage)));
    }

    [HttpDelete("{id}/delete-account")]
    [Authorize<ManageUsersRequirement>]
    public async Task<IResult> DeleteAccount([FromRoute] Guid orgId, Guid id)
    {
        var currentUserId = _userService.GetProperUserId(User);
        if (currentUserId == null)
        {
            return TypedResults.Unauthorized();
        }

        var commandResult = await _deleteClaimedOrganizationUserAccountCommand.DeleteUserAsync(orgId, id, currentUserId.Value);

        return commandResult.Result.Match<IResult>(
            error => error is NotFoundError
                ? TypedResults.NotFound(new ErrorResponseModel(error.Message))
                : TypedResults.BadRequest(new ErrorResponseModel(error.Message)),
            TypedResults.Ok
        );
    }

    [HttpDelete("delete-account")]
    [Authorize<ManageUsersRequirement>]
    public async Task<ListResponseModel<OrganizationUserBulkResponseModel>> BulkDeleteAccount([FromRoute] Guid orgId, [FromBody] OrganizationUserBulkRequestModel model)
    {
        var currentUserId = _userService.GetProperUserId(User);
        if (currentUserId == null)
        {
            throw new UnauthorizedAccessException();
        }

        var result = await _deleteClaimedOrganizationUserAccountCommand.DeleteManyUsersAsync(orgId, model.Ids, currentUserId.Value);

        var responses = result.Select(r => r.Result.Match(
            error => new OrganizationUserBulkResponseModel(r.Id, error.Message),
            _ => new OrganizationUserBulkResponseModel(r.Id, string.Empty)
        ));

        return new ListResponseModel<OrganizationUserBulkResponseModel>(responses);
    }

    [HttpPut("{id}/revoke")]
    [Authorize<ManageUsersRequirement>]
    public async Task RevokeAsync([FromRoute] Guid orgId, Guid id)
    {
        await RestoreOrRevokeUserAsync(orgId, id, (orgUser, userId) => _revokeOrganizationUserCommand.RevokeUserAsync(orgUser, userId, RevocationReason.Manual));
    }

    [HttpPut("revoke-self")]
    [Authorize<MemberRequirement>]
    public async Task<IResult> RevokeSelfAsync([FromRoute] Guid orgId)
    {
        var userId = _userService.GetProperUserId(User);
        if (!userId.HasValue)
        {
            throw new UnauthorizedAccessException();
        }

        var result = await _selfRevokeOrganizationUserCommand.SelfRevokeUserAsync(orgId, userId.Value);
        return Handle(result);
    }

    [HttpPut("revoke")]
    [Authorize<ManageUsersRequirement>]
    public async Task<ListResponseModel<OrganizationUserBulkResponseModel>> BulkRevokeAsync([FromRoute] Guid orgId, [FromBody] OrganizationUserBulkRequestModel model)
    {
        var currentUserId = _userService.GetProperUserId(User);
        if (currentUserId == null)
        {
            throw new UnauthorizedAccessException();
        }

        var results = await _revokeOrganizationUserCommandVNext.RevokeUsersAsync(
            new V2_RevokeOrganizationUserCommand.RevokeOrganizationUsersRequest(
                orgId,
                model.Ids.ToArray(),
                new StandardUser(currentUserId.Value, await _currentContext.OrganizationOwner(orgId)),
                RevocationReason.Manual));

        return new ListResponseModel<OrganizationUserBulkResponseModel>(results
            .Select(result => new OrganizationUserBulkResponseModel(result.Id,
                result.Result.Match(
                    error => error.Message,
                    _ => string.Empty
                ))));
    }

    [HttpPut("{id}/restore")]
    [Authorize<ManageUsersRequirement>]
    [Obsolete("This endpoint is deprecated. Use _vNext endpoint instead. This will be removed in a future release.")]
    public async Task RestoreAsync([FromRoute] Guid orgId, Guid id)
    {
        await RestoreOrRevokeUserAsync(orgId, id, (orgUser, userId) => _restoreOrganizationUserCommand.RestoreUserAsync(orgUser, userId, null));
    }


    [HttpPut("{id}/restore/vnext")]
    [Authorize<ManageUsersRequirement>]
    public async Task RestoreAsync_vNext([FromRoute] Guid orgId, Guid id, [FromBody] OrganizationUserRestoreRequest request)
    {
        await RestoreOrRevokeUserAsync(orgId, id, (orgUser, userId) => _restoreOrganizationUserCommand.RestoreUserAsync(orgUser, userId, request.DefaultUserCollectionName));
    }

    [HttpPut("restore")]
    [Authorize<ManageUsersRequirement>]
    public async Task<ListResponseModel<OrganizationUserBulkResponseModel>> BulkRestoreAsync([FromRoute] Guid orgId, [FromBody] OrganizationUserBulkRequestModel model)
    {
        return await RestoreOrRevokeUsersAsync(orgId, model,
            (orgId, orgUserIds, restoringUserId) => _restoreOrganizationUserCommand.RestoreUsersAsync(orgId, orgUserIds,
                restoringUserId, _userService, model.DefaultUserCollectionName));
    }

    [HttpPut("enable-secrets-manager")]
    [Authorize<ManageUsersRequirement>]
    public async Task BulkEnableSecretsManagerAsync([FromRoute] Guid orgId,
        [FromBody] OrganizationUserBulkRequestModel model)
    {
        var orgUsers = (await _organizationUserRepository.GetManyAsync(model.Ids))
            .Where(ou => ou.OrganizationId == orgId && !ou.AccessSecretsManager).ToList();
        if (orgUsers.Count == 0)
        {
            throw new BadRequestException("Users invalid.");
        }

        var additionalSmSeatsRequired = await _countNewSmSeatsRequiredQuery.CountNewSmSeatsRequiredAsync(orgId, orgUsers.Count);
        if (additionalSmSeatsRequired > 0)
        {
            // Self-hosted instances can't autoscale their Stripe subscription, so reject before touching billing.
            if (_globalSettings.SelfHosted)
            {
                throw new BadRequestException(new V2_UpdateUserCommand.CannotAutoscaleSecretsManagerSeatsOnSelfHost().Message);
            }

            var organization = await _organizationRepository.GetByIdAsync(orgId);
            var plan = await _pricingClient.GetPlanOrThrow(organization!.PlanType);
            var update = new SecretsManagerSubscriptionUpdate(organization, plan, true)
                .AdjustSeats(additionalSmSeatsRequired);
            await _updateSecretsManagerSubscriptionCommand.UpdateSubscriptionAsync(update);
        }

        foreach (var orgUser in orgUsers)
        {
            orgUser.AccessSecretsManager = true;
        }

        await _organizationUserRepository.ReplaceManyAsync(orgUsers);
    }

    /// <summary>
    /// Grants Secrets Manager access to the specified members, returning a result per member. See
    /// <see cref="IBulkEnableSecretsManagerCommand"/>.
    /// </summary>
    [HttpPut("enable-secrets-manager/vnext")]
    [Authorize<ManageUsersRequirement>]
    [Bitwarden.Server.Sdk.Features.RequireFeature(FeatureFlagKeys.MembersTableV2)]
    [ProducesResponseType(typeof(ListResponseModel<OrganizationUserBulkResponseModel>), (int)HttpStatusCode.OK)]
    public async Task<IResult> BulkEnableSecretsManagerVNextAsync([BindOrganization] Organization organization,
        [FromBody] OrganizationUserBulkRequestModel model)
    {
        var organizationUsers = (await _organizationUserRepository.GetManyAsync(model.Ids))
            .ToDictionary(organizationUser => organizationUser.Id);

        var result = await _bulkEnableSecretsManagerCommand.BulkEnableSecretsManagerAsync(
            new BulkEnableSecretsManagerRequest(organization,
                model.Ids.Distinct().ToDictionary(id => id, id => organizationUsers.GetValueOrDefault(id))));

        return Handle(result, results => TypedResults.Ok(
            new ListResponseModel<OrganizationUserBulkResponseModel>(results.Select(r =>
                new OrganizationUserBulkResponseModel(r.Id, r.Result.Match(
                    error => error.Message,
                    _ => string.Empty))))));
    }

    /// <summary>
    /// Grants PAM access to the specified members. See <see cref="IBulkEnablePamCommand"/>.
    /// </summary>
    [HttpPut("enable-pam")]
    [Authorize<ManageUsersRequirement>]
    public async Task<IResult> BulkEnablePamAsync([BindOrganization] Organization organization,
        [FromBody] OrganizationUserBulkRequestModel model)
    {
        var result = await _bulkEnablePamCommand.BulkEnablePamAsync(organization, model.Ids);
        return Handle(result);
    }

    /// <summary>
    /// Grants PAM access to the specified members, returning a result per member. See
    /// <see cref="V2_BulkEnablePamCommand.IBulkEnablePamCommand"/>.
    /// </summary>
    [HttpPut("enable-pam/vnext")]
    [Authorize<ManageUsersRequirement>]
    [Bitwarden.Server.Sdk.Features.RequireFeature(FeatureFlagKeys.MembersTableV2)]
    [ProducesResponseType(typeof(ListResponseModel<OrganizationUserBulkResponseModel>), (int)HttpStatusCode.OK)]
    public async Task<IResult> BulkEnablePamVNextAsync([BindOrganization] Organization organization,
        [FromBody] OrganizationUserBulkRequestModel model)
    {
        var organizationUsers = (await _organizationUserRepository.GetManyAsync(model.Ids))
            .ToDictionary(organizationUser => organizationUser.Id);

        var result = await _bulkEnablePamCommandVNext.BulkEnablePamAsync(
            new V2_BulkEnablePamCommand.BulkEnablePamRequest(organization,
                model.Ids.Distinct().ToDictionary(id => id, id => organizationUsers.GetValueOrDefault(id))));

        return Handle(result, results => TypedResults.Ok(
            new ListResponseModel<OrganizationUserBulkResponseModel>(results.Select(r =>
                new OrganizationUserBulkResponseModel(r.Id, r.Result.Match(
                    error => error.Message,
                    _ => string.Empty))))));
    }

    [HttpPost("{id}/auto-confirm")]
    [Authorize<ManageUsersRequirement>]
    public async Task<IResult> AutomaticallyConfirmOrganizationUserAsync(
        [BindOrganization] Organization organization,
        [FromRoute] Guid id,
        [FromBody] OrganizationUserConfirmRequestModel model)
    {
        var request = new BulkAutomaticallyConfirmOrganizationUsersRequest
        {
            Organization = organization,
            DefaultUserCollectionName = model.DefaultUserCollectionName,
            UsersToConfirm = [new BulkAutoConfirmUserEntry { OrganizationUserId = id, Key = model.Key }],
        };

        var result = (await _bulkAutomaticallyConfirmOrganizationUsersCommand.RunAsync(request)).Single();

        return Handle(result.Result);
    }

    [HttpGet("pending-auto-confirm")]
    [Authorize<ManageUsersRequirement>]
    public async Task<ListResponseModel<OrganizationUserPendingAutoConfirmResponseModel>> GetPendingAutoConfirmUsersAsync([FromRoute] Guid orgId)
    {
        var pendingUsers = await _getPendingAutoConfirmUsersQuery.GetPendingAutoConfirmUsersAsync(orgId);
        return new ListResponseModel<OrganizationUserPendingAutoConfirmResponseModel>(
            pendingUsers.Select(u => new OrganizationUserPendingAutoConfirmResponseModel(u)));
    }

    [HttpPost("bulk-auto-confirm")]
    [Authorize<ManageUsersRequirement>]
    public async Task<ListResponseModel<OrganizationUserBulkResponseModel>> BulkAutomaticallyConfirmOrganizationUsersAsync(
        [BindOrganization] Organization organization,
        [FromBody] OrganizationUserBulkConfirmRequestModel model)
    {
        var request = new BulkAutomaticallyConfirmOrganizationUsersRequest
        {
            Organization = organization,
            DefaultUserCollectionName = model.DefaultUserCollectionName,
            UsersToConfirm = model.Keys
                .Select(entry => new BulkAutoConfirmUserEntry
                {
                    OrganizationUserId = entry.Id,
                    Key = entry.Key,
                })
                .ToList(),
        };

        var results = await _bulkAutomaticallyConfirmOrganizationUsersCommand.RunAsync(request);

        return new ListResponseModel<OrganizationUserBulkResponseModel>(results
            .Select(r => new OrganizationUserBulkResponseModel(r.Id,
                r.Result.Match(
                    error => error.Message,
                    _ => string.Empty))));
    }

    private async Task RestoreOrRevokeUserAsync(
        Guid orgId,
        Guid id,
        Func<Core.Entities.OrganizationUser, Guid?, Task> statusAction)
    {
        var userId = _userService.GetProperUserId(User);
        var orgUser = await _organizationUserRepository.GetByIdAsync(id);
        if (orgUser == null || orgUser.OrganizationId != orgId)
        {
            throw new NotFoundException();
        }

        await statusAction(orgUser, userId);
    }

    private async Task<ListResponseModel<OrganizationUserBulkResponseModel>> RestoreOrRevokeUsersAsync(
        Guid orgId,
        OrganizationUserBulkRequestModel model,
        Func<Guid, IEnumerable<Guid>, Guid?, Task<List<Tuple<Core.Entities.OrganizationUser, string>>>> statusAction)
    {
        var userId = _userService.GetProperUserId(User);
        var result = await statusAction(orgId, model.Ids, userId.Value);
        return new ListResponseModel<OrganizationUserBulkResponseModel>(result.Select(r =>
            new OrganizationUserBulkResponseModel(r.Item1.Id, r.Item2)));
    }

    private async Task<IDictionary<Guid, bool>> GetClaimedByOrganizationStatusAsync(Guid orgId, IEnumerable<Guid> userIds)
    {
        var usersOrganizationClaimedStatus = await _getOrganizationUsersClaimedStatusQuery.GetUsersOrganizationClaimedStatusAsync(orgId, userIds);
        return usersOrganizationClaimedStatus;
    }

    [HttpPost("/organizations/users/invite-link/accept")]
    public async Task<IResult> AcceptInviteLink([FromBody] AcceptOrganizationInviteLinkRequestModel model)
    {
        var user = await _userService.GetUserByPrincipalAsync(User);
        if (user == null)
        {
            throw new UnauthorizedAccessException();
        }

        var result = await _acceptOrganizationInviteLinkCommand.AcceptAsync(new AcceptOrganizationInviteLinkRequest
        {
            OrganizationId = model.OrganizationId,
            Code = model.Code,
            User = user,
            ResetPasswordKey = model.ResetPasswordKey,
            ResetPasswordKeyContainedKeyId = KeyId.FromHexEncodedString(model.ResetPasswordKeyContainedKeyId),
        });

        return Handle(result, _ => TypedResults.Ok());
    }

    [HttpPost("/organizations/users/invite-link/confirm")]
    [Bitwarden.Server.Sdk.Features.RequireFeature(FeatureFlagKeys.InviteLinkAutoConfirm)]
    public async Task<IResult> ConfirmInviteLink([FromBody] ConfirmOrganizationInviteLinkRequestModel model)
    {
        var user = await _userService.GetUserByPrincipalAsync(User);
        if (user == null)
        {
            throw new UnauthorizedAccessException();
        }

        var result = await _confirmOrganizationInviteLinkCommand.ConfirmAsync(new ConfirmOrganizationInviteLinkRequest
        {
            OrganizationId = model.OrganizationId,
            Code = model.Code,
            User = user,
            OrgUserKey = model.OrgUserKey,
            ResetPasswordKey = model.ResetPasswordKey,
            ResetPasswordKeyContainedKeyId = KeyId.FromHexEncodedString(model.ResetPasswordKeyContainedKeyId),
            DefaultUserCollectionName = model.DefaultUserCollectionName,
        });

        return Handle(result, _ => TypedResults.Ok());
    }

    [HttpPost("/organizations/users/invite-link/invite")]
    [ProducesResponseType(typeof(OrganizationInviteResponseModel), (int)HttpStatusCode.OK)]
    public async Task<IResult> GetInvite([FromBody] GetOrganizationInviteRequestModel model)
    {
        var user = await _userService.GetUserByPrincipalAsync(User);
        if (user == null)
        {
            throw new UnauthorizedAccessException();
        }

        var result = await _getOrganizationInviteQuery.GetInviteAsync(new GetOrganizationInviteRequest
        {
            OrganizationId = model.OrganizationId,
            Code = model.Code,
            User = user,
        });

        return Handle(result, invite => TypedResults.Ok(new OrganizationInviteResponseModel(invite)));
    }
}
