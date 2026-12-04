using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Enums.Partnerships;
using Bit.Core.AdminConsole.OrganizationFeatures.Partnerships.Interfaces;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.AdminConsole.Utilities.v2.Results;
using Bit.Core.Enums;
using Bit.Core.Services;

namespace Bit.Core.AdminConsole.OrganizationFeatures.Partnerships;

public class SetOrganizationPartnershipStatusCommand(
    IOrganizationPartnershipRepository organizationPartnershipRepository,
    IEventService eventService,
    TimeProvider timeProvider)
    : ISetOrganizationPartnershipStatusCommand
{
    public async Task<CommandResult<OrganizationPartnership>> SetStatusAsync(Guid organizationId, PartnershipStatus status)
    {
        var partnership = await organizationPartnershipRepository.GetByOrganizationIdAsync(organizationId);
        if (partnership is null)
        {
            return new PartnershipNotFound();
        }

        if (partnership.Status == status)
        {
            return partnership;
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        partnership.Status = status;
        partnership.RevisionDate = now;
        await organizationPartnershipRepository.ReplaceAsync(partnership);
        await eventService.LogOrganizationPartnershipEventAsync(partnership.OrganizationId,
            status == PartnershipStatus.Active ? EventType.Partnership_Reactivated : EventType.Partnership_Deactivated,
            now);

        return partnership;
    }
}
