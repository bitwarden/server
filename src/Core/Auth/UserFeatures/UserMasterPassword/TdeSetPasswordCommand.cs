using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.GetOrganizationUserForUser;
using Bit.Core.Auth.Models.Data;
using Bit.Core.Auth.UserFeatures.UserMasterPassword.Data;
using Bit.Core.Auth.UserFeatures.UserMasterPassword.Interfaces;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.Repositories;
using Bit.Core.Services;

namespace Bit.Core.Auth.UserFeatures.UserMasterPassword;

public class TdeSetPasswordCommand : ITdeSetPasswordCommand
{
    private readonly IUserRepository _userRepository;
    private readonly IMasterPasswordService _masterPasswordService;
    private readonly IGetOrganizationUserForUserQuery _getOrganizationUserForUserQuery;
    private readonly IOrganizationRepository _organizationRepository;
    private readonly IEventService _eventService;

    public TdeSetPasswordCommand(
        IUserRepository userRepository,
        IMasterPasswordService masterPasswordService,
        IGetOrganizationUserForUserQuery getOrganizationUserForUserQuery,
        IOrganizationRepository organizationRepository,
        IEventService eventService)
    {
        _userRepository = userRepository;
        _masterPasswordService = masterPasswordService;
        _getOrganizationUserForUserQuery = getOrganizationUserForUserQuery;
        _organizationRepository = organizationRepository;
        _eventService = eventService;
    }

    public async Task SetMasterPasswordAsync(User user, SetInitialMasterPasswordDataModel masterPasswordDataModel)
    {
        if (user.PublicKey == null || user.PrivateKey == null)
        {
            throw new BadRequestException("TDE user account keys must be set before setting initial master password.");
        }

        var org = await _organizationRepository.GetByIdentifierAsync(masterPasswordDataModel.OrgSsoIdentifier);
        if (org == null)
        {
            throw new BadRequestException("Organization SSO identifier is invalid.");
        }

        var orgUser = await _getOrganizationUserForUserQuery.GetAsync(org.Id, user);
        if (orgUser == null)
        {
            throw new BadRequestException("User not found within organization.");
        }

        var setMasterPasswordTask = _masterPasswordService.BuildUpdateUserDelegateSetInitialMasterPassword(user,
            new SetInitialPasswordData
            {
                MasterPasswordUnlock = masterPasswordDataModel.MasterPasswordUnlock,
                MasterPasswordAuthentication = masterPasswordDataModel.MasterPasswordAuthentication,
                MasterPasswordHint = masterPasswordDataModel.MasterPasswordHint,
            });

        await _userRepository.ExecuteInTransactionAsync([setMasterPasswordTask]);

        await _eventService.LogUserEventAsync(user.Id, EventType.User_ChangedPassword);
    }
}
