using Bit.CurrentUser;
using Bit.HttpExtensions;
using Bit.Pam.Repositories;
using Bit.Services.Pam.Api.Models.Request;
using Bit.Services.Pam.Api.Models.Response;
using Bit.Services.Pam.OrganizationFeatures.Commands.Interfaces;
using Bit.Services.Pam.OrganizationFeatures.Queries.Interfaces;

namespace Bit.Services.Pam.Api.Endpoints.Handlers;

/// <summary>Handler for the <c>leases</c> resource.</summary>
public class LeaseEndpointsHandler(
    ICurrentUserContext currentUserContext,
    TimeProvider timeProvider,
    IListActiveLeasesQuery listActiveLeasesQuery,
    IAccessLeaseRepository accessLeaseRepository,
    IRevokeAccessLeaseCommand revokeAccessLeaseCommand,
    IRequestLeaseExtensionCommand requestLeaseExtensionCommand)
{
    public async Task<ListResponseModel<AccessLeaseResponseModel>> GetActive()
    {
        var userId = currentUserContext.UserId;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var leases = await listActiveLeasesQuery.GetActiveAsync(userId, now);
        return new ListResponseModel<AccessLeaseResponseModel>(
            leases.Select(l => new AccessLeaseResponseModel(l, now)));
    }

    public async Task<ListResponseModel<AccessLeaseResponseModel>> GetMine()
    {
        var userId = currentUserContext.UserId;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var leases = await accessLeaseRepository.GetManyActiveByRequesterIdAsync(userId, now);
        return new ListResponseModel<AccessLeaseResponseModel>(
            leases.Select(l => new AccessLeaseResponseModel(l, now)));
    }

    public async Task Revoke(Guid id, AccessLeaseRevokeRequestModel model)
    {
        var userId = currentUserContext.UserId;
        await revokeAccessLeaseCommand.RevokeAsync(userId, id, model.Reason);
    }

    public async Task<AccessRequestDetailsResponseModel> Extend(Guid id, AccessLeaseExtensionRequestModel model)
    {
        var userId = currentUserContext.UserId;
        var details = await requestLeaseExtensionCommand.ExtendAsync(userId, model.ToSubmission(id));
        return new AccessRequestDetailsResponseModel(details);
    }
}
