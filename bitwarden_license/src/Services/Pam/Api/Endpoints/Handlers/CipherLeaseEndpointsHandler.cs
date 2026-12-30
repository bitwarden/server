using Bit.CurrentUser;
using Bit.Services.Pam.Api.Models.Request;
using Bit.Services.Pam.Api.Models.Response;
using Bit.Services.Pam.OrganizationFeatures.Commands.Interfaces;
using Bit.Services.Pam.OrganizationFeatures.Queries.Interfaces;

namespace Bit.Services.Pam.Api.Endpoints.Handlers;

/// <summary>Handler for the <c>leases/ciphers/{id}</c> resource.</summary>
public class CipherLeaseEndpointsHandler(
    ICurrentUserContext currentUserContext,
    TimeProvider timeProvider,
    IAccessPreCheckQuery preCheckQuery,
    IGetCipherAccessStateQuery cipherAccessStateQuery,
    ISubmitAccessRequestCommand submitAccessRequestCommand)
{
    public async Task<AccessPreCheckResponseModel> PreCheck(Guid id)
    {
        var userId = currentUserContext.UserId;
        var result = await preCheckQuery.PreCheckAsync(userId, id);
        return new AccessPreCheckResponseModel(id, result);
    }

    public async Task<CipherAccessStateResponseModel> State(Guid id)
    {
        var userId = currentUserContext.UserId;
        var result = await cipherAccessStateQuery.GetStateAsync(userId, id);
        return new CipherAccessStateResponseModel(result);
    }

    public async Task<AccessRequestResultResponseModel> Post(Guid id, AccessRequestCreateRequestModel model)
    {
        var userId = currentUserContext.UserId;
        var result = await submitAccessRequestCommand.SubmitAsync(userId, id, model.ToSubmission());
        return new AccessRequestResultResponseModel(result, timeProvider.GetUtcNow().UtcDateTime);
    }
}
