using Bit.Services.Pam.Api.Endpoints.Handlers;
using Bit.Services.Pam.Api.Models.Request;

namespace Bit.Services.Pam.Api.Endpoints;

/// <summary>
/// The <c>access-requests</c> resource: lease requests through their lifecycle (the requester's own queue plus the
/// approver's queue and decision).
/// </summary>
internal static class AccessRequestEndpoints
{
    public static RouteGroupBuilder MapAccessRequestEndpoints(this RouteGroupBuilder group)
    {
        group.WithTags("AccessRequests");

        group.MapGet("inbox", (AccessRequestEndpointsHandler handler) => handler.GetInbox())
            .WithName("Pam_AccessRequests_GetInbox");

        group.MapGet("approved", (AccessRequestEndpointsHandler handler) => handler.GetApproved())
            .WithName("Pam_AccessRequests_GetApproved");

        group.MapGet("history",
                (AccessRequestEndpointsHandler handler,
                    [AsParameters] AccessRequestHistoryRequestModel model) => handler.GetHistory(model))
            .WithName("Pam_AccessRequests_GetHistory");

        group.MapGet("mine", (AccessRequestEndpointsHandler handler) => handler.GetMine())
            .WithName("Pam_AccessRequests_GetMine");

        group.MapGet("{id:guid}",
            (Guid id, AccessRequestEndpointsHandler handler) => handler.GetDetails(id))
            .WithName("Pam_AccessRequests_GetDetails");

        group.MapPost("{id:guid}/decision",
            (Guid id, AccessDecisionRequestModel model, AccessRequestEndpointsHandler handler) =>
                handler.Decide(id, model))
            .WithName("Pam_AccessRequests_Decide");

        group.MapPost("{id:guid}/activate",
            (Guid id, AccessRequestEndpointsHandler handler) => handler.Activate(id))
            .WithName("Pam_AccessRequests_Activate");

        group.MapPost("{id:guid}/revoke",
            async (Guid id, AccessRequestRevokeRequestModel? model, AccessRequestEndpointsHandler handler) =>
            {
                await handler.Revoke(id, model);
                return TypedResults.NoContent();
            })
            .WithName("Pam_AccessRequests_Revoke");

        return group;
    }
}
