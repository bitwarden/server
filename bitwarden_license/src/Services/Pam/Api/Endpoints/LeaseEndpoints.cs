using Bit.Services.Pam.Api.Endpoints.Handlers;
using Bit.Services.Pam.Api.Models.Request;

namespace Bit.Services.Pam.Api.Endpoints;

/// <summary>
/// The <c>leases</c> resource: the caller's own leases, the governance surface over manageable collections, and the
/// per-lease actions (revoke, extend).
/// </summary>
internal static class LeaseEndpoints
{
    public static RouteGroupBuilder MapLeaseEndpoints(this RouteGroupBuilder group)
    {
        group.WithTags("Leases");

        group.MapGet("active", (LeaseEndpointsHandler handler) => handler.GetActive())
            .WithName("Pam_Leases_GetActive");

        group.MapGet("mine", (LeaseEndpointsHandler handler) => handler.GetMine())
            .WithName("Pam_Leases_GetMine");

        group.MapPost("{id:guid}/revoke",
            async (Guid id, AccessLeaseRevokeRequestModel model, LeaseEndpointsHandler handler) =>
            {
                await handler.Revoke(id, model);
                return TypedResults.NoContent();
            })
            .WithName("Pam_Leases_Revoke");

        group.MapPost("{id:guid}/extend",
            (Guid id, AccessLeaseExtensionRequestModel model, LeaseEndpointsHandler handler) =>
                handler.Extend(id, model))
            .WithName("Pam_Leases_Extend");

        return group;
    }
}
