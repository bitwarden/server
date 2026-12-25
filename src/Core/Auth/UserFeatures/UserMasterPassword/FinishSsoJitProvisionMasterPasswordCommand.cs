using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.GetOrganizationUserForUser;
using Bit.Core.Auth.Models.Data;
using Bit.Core.Auth.UserFeatures.UserMasterPassword.Interfaces;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.OrganizationFeatures.OrganizationUsers.Interfaces;
using Bit.Core.Repositories;
using Bit.Core.Services;

namespace Bit.Core.Auth.UserFeatures.UserMasterPassword;

public class FinishSsoJitProvisionMasterPasswordCommand(
    IUserRepository userRepository,
    IUserService userService,
    IMasterPasswordService masterPasswordService,
    IGetOrganizationUserForUserQuery getOrganizationUserForUserQuery,
    IOrganizationRepository organizationRepository,
    IEventService eventService,
    IAcceptOrgUserCommand acceptOrgUserCommand) : IFinishSsoJitProvisionMasterPasswordCommand
{
    private readonly IUserRepository _userRepository = userRepository;
    private readonly IUserService _userService = userService;
    private readonly IMasterPasswordService _masterPasswordService = masterPasswordService;
    private readonly IGetOrganizationUserForUserQuery _getOrganizationUserForUserQuery = getOrganizationUserForUserQuery;
    private readonly IOrganizationRepository _organizationRepository = organizationRepository;
    private readonly IEventService _eventService = eventService;
    private readonly IAcceptOrgUserCommand _acceptOrgUserCommand = acceptOrgUserCommand;

    /// <inheritdoc/>
    public async Task FinishProvisionAsync(
        User user,
        SetInitialMasterPasswordDataModel masterPasswordDataModel,
        bool acceptOrganizationInvite = true)
    {
        if (user.Key != null)
        {
            throw new BadRequestException("User already has a master password set.");
        }

        // SSO JIT provisioned users have no keypair. A TDE user already has one; never replace it.
        if (!string.IsNullOrWhiteSpace(user.PublicKey) || !string.IsNullOrWhiteSpace(user.PrivateKey))
        {
            throw new BadRequestException("User account keys are already initialized.");
        }

        if (masterPasswordDataModel.AccountKeys == null)
        {
            throw new BadRequestException("Account keys are required.");
        }

        var org = await _organizationRepository.GetByIdentifierAsync(masterPasswordDataModel.OrgSsoIdentifier)
            ?? throw new BadRequestException("Organization SSO identifier is invalid.");

        var orgUser = await _getOrganizationUserForUserQuery.GetAsync(org.Id, user)
            ?? throw new BadRequestException("User not found within organization.");

        var actions = new List<DatabaseTransactionAction>
        {
            _userRepository.SetV2AccountCryptographicState(user.Id, masterPasswordDataModel.AccountKeys),
            _masterPasswordService.BuildUpdateUserDelegateSetInitialMasterPassword(
                user,
                masterPasswordDataModel.ToSetInitialPasswordData())
        };

        var containedKeyId = masterPasswordDataModel.MasterPasswordUnlock.ContainedKeyId;
        if (containedKeyId is not null)
        {
            actions.Add(_userRepository.SetUserKeyId(user.Id, containedKeyId));
        }

        await _userRepository.ExecuteInTransactionAsync(actions);

        await _eventService.LogUserEventAsync(user.Id, EventType.User_ChangedPassword);

        if (acceptOrganizationInvite)
        {
            await _acceptOrgUserCommand.AcceptOrgUserAsync(orgUser, user, _userService);
        }
    }
}
