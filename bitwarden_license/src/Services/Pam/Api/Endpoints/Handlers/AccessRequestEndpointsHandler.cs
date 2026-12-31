using Bit.CurrentUser;
using Bit.HttpExtensions;
using Bit.Services.Pam.Api.Models.Request;
using Bit.Services.Pam.Api.Models.Response;
using Bit.Services.Pam.OrganizationFeatures.Commands.Interfaces;
using Bit.Services.Pam.OrganizationFeatures.Queries.Interfaces;

namespace Bit.Services.Pam.Api.Endpoints.Handlers;

/// <summary>Handler for the <c>access-requests</c> resource.</summary>
public class AccessRequestEndpointsHandler(
    ICurrentUserContext currentUserContext,
    TimeProvider timeProvider,
    IListInboxRequestsQuery listInboxRequestsQuery,
    IListInboxHistoryQuery listInboxHistoryQuery,
    IListMyAccessRequestsQuery listMyAccessRequestsQuery,
    IDecideAccessRequestCommand decideAccessRequestCommand,
    IActivateAccessRequestCommand activateAccessRequestCommand,
    ICancelAccessRequestCommand cancelAccessRequestCommand,
    IGetAccessRequestDetailsQuery getAccessRequestDetailsQuery)
{
    public async Task<ListResponseModel<AccessRequestDetailsResponseModel>> GetInbox()
    {
        var userId = currentUserContext.UserId;
        var requests = await listInboxRequestsQuery.GetPendingAsync(userId, timeProvider.GetUtcNow().UtcDateTime);
        return new ListResponseModel<AccessRequestDetailsResponseModel>(
            requests.Select(r => new AccessRequestDetailsResponseModel(r)));
    }

    public async Task<ListResponseModel<AccessRequestDetailsResponseModel>> GetApproved()
    {
        var userId = currentUserContext.UserId;
        var requests = await listInboxRequestsQuery.GetApprovedAsync(userId, timeProvider.GetUtcNow().UtcDateTime);
        return new ListResponseModel<AccessRequestDetailsResponseModel>(
            requests.Select(r => new AccessRequestDetailsResponseModel(r)));
    }

    public async Task<AccessRequestHistoryPageResponseModel> GetHistory(AccessRequestHistoryRequestModel model)
    {
        var options = model.ToQueryOptions();
        var userId = currentUserContext.UserId;
        var page = await listInboxHistoryQuery.GetHistoryAsync(userId, timeProvider.GetUtcNow().UtcDateTime, options);
        return new AccessRequestHistoryPageResponseModel(page);
    }

    public async Task<ListResponseModel<AccessRequestDetailsResponseModel>> GetMine()
    {
        var userId = currentUserContext.UserId;
        var requests = await listMyAccessRequestsQuery.GetMineAsync(userId, timeProvider.GetUtcNow().UtcDateTime);
        return new ListResponseModel<AccessRequestDetailsResponseModel>(
            requests.Select(r => new AccessRequestDetailsResponseModel(r)));
    }

    public async Task<AccessRequestDetailsResponseModel> GetDetails(Guid id)
    {
        var userId = currentUserContext.UserId;
        var details = await getAccessRequestDetailsQuery.GetDetailsAsync(userId, id, timeProvider.GetUtcNow().UtcDateTime);
        return new AccessRequestDetailsResponseModel(details);
    }

    public async Task<AccessRequestDetailsResponseModel> Decide(Guid id, AccessDecisionRequestModel model)
    {
        var userId = currentUserContext.UserId;
        var result = await decideAccessRequestCommand.DecideAsync(userId, id, model.ToSubmission());
        return new AccessRequestDetailsResponseModel(result);
    }

    public async Task<AccessLeaseResponseModel> Activate(Guid id)
    {
        var userId = currentUserContext.UserId;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var lease = await activateAccessRequestCommand.ActivateAsync(userId, id, now);
        return new AccessLeaseResponseModel(lease, now);
    }

    public async Task Revoke(Guid id, AccessRequestRevokeRequestModel? model)
    {
        var userId = currentUserContext.UserId;
        await cancelAccessRequestCommand.CancelAsync(userId, id, model?.Reason);
    }
}
