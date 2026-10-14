using Bit.Core.AdminConsole.Context;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.InviteUsers.Models;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.OrganizationUserAction;
using Bit.Core.AdminConsole.Utilities.DebuggingInstruments;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Microsoft.Extensions.Logging;

namespace Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.InviteUsers;

public class ResendOrganizationInviteCommand : IResendOrganizationInviteCommand
{
    private readonly IOrganizationUserRepository _organizationUserRepository;
    private readonly IOrganizationRepository _organizationRepository;
    private readonly ISendOrganizationInvitesCommand _sendOrganizationInvitesCommand;
    private readonly IEventService _eventService;
    private readonly ILogger<ResendOrganizationInviteCommand> _logger;
    private readonly IScopedOrganizationApiKeyContext _scopedOrganizationApiKeyContext;

    public ResendOrganizationInviteCommand(
        IOrganizationUserRepository organizationUserRepository,
        IOrganizationRepository organizationRepository,
        ISendOrganizationInvitesCommand sendOrganizationInvitesCommand,
        IEventService eventService,
        ILogger<ResendOrganizationInviteCommand> logger,
        IScopedOrganizationApiKeyContext scopedOrganizationApiKeyContext)
    {
        _organizationUserRepository = organizationUserRepository;
        _organizationRepository = organizationRepository;
        _sendOrganizationInvitesCommand = sendOrganizationInvitesCommand;
        _eventService = eventService;
        _logger = logger;
        _scopedOrganizationApiKeyContext = scopedOrganizationApiKeyContext;
    }

    public async Task ResendInviteAsync(Guid organizationId, Guid? invitingUserId, Guid organizationUserId,
        bool initOrganization = false, EventSystemUser? systemUser = null)
    {
        var organizationUser = await _organizationUserRepository.GetByIdAsync(organizationUserId);
        if (organizationUser == null || organizationUser.OrganizationId != organizationId ||
            organizationUser.Status != OrganizationUserStatusType.Invited)
        {
            throw new BadRequestException("User invalid.");
        }

        if (_scopedOrganizationApiKeyContext.IsScopedOrganizationApiKey && organizationUser.Type != OrganizationUserType.User)
        {
            throw new BadRequestException(new ScopedApiKeyCanOnlyManageUsers().Message);
        }

        _logger.LogUserInviteStateDiagnostics(organizationUser);

        var organization = await _organizationRepository.GetByIdAsync(organizationUser.OrganizationId);
        if (organization == null)
        {
            throw new BadRequestException("Organization invalid.");
        }
        await SendInviteAsync(organizationUser, organization, initOrganization, invitingUserId);
        await LogReinvitedEventAsync(organizationUser, systemUser);
    }

    private async Task LogReinvitedEventAsync(OrganizationUser organizationUser, EventSystemUser? systemUser)
    {
        if (systemUser.HasValue)
        {
            await _eventService.LogOrganizationUserEventAsync(organizationUser, EventType.OrganizationUser_Reinvited,
                systemUser.Value);
        }
        else
        {
            await _eventService.LogOrganizationUserEventAsync(organizationUser, EventType.OrganizationUser_Reinvited);
        }
    }

    private async Task SendInviteAsync(OrganizationUser organizationUser, Organization organization,
        bool initOrganization, Guid? invitingUserId) =>
        await _sendOrganizationInvitesCommand.SendInvitesAsync(new SendInvitesRequest(
            users: [organizationUser],
            organization: organization,
            initOrganization: initOrganization,
            invitingUserId: invitingUserId));
}
