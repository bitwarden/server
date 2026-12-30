// FIXME: Update this file to be null safe and then delete the line below
#nullable disable

using Bit.Api.AdminConsole.Authorization;
using Bit.Api.AdminConsole.Authorization.Providers.Requirements;
using Bit.Api.Models.Response;
using Bit.Api.Providers.Models.Request;
using Bit.Api.Providers.Models.Response;
using Bit.Core.AdminConsole.Models.Business.Provider;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.AdminConsole.Services;
using Bit.Core.Exceptions;
using Bit.Core.Services;
using Bit.CurrentUser;
using Bit.OrganizationAuthorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bit.Api.Providers.Controllers;

[Route("providers/{providerId:guid}/users")]
[Authorize("Application")]
public class ProviderUsersController : Controller
{
    private readonly IProviderUserRepository _providerUserRepository;
    private readonly IProviderService _providerService;
    private readonly IUserService _userService;
    private readonly ICurrentUserContext _currentUserContext;

    public ProviderUsersController(
        IProviderUserRepository providerUserRepository,
        IProviderService providerService,
        IUserService userService,
        ICurrentUserContext currentUserContext)
    {
        _providerUserRepository = providerUserRepository;
        _providerService = providerService;
        _userService = userService;
        _currentUserContext = currentUserContext;
    }

    [HttpGet("{id:guid}")]
    [Authorize<ManageProviderUsersRequirement>]
    public async Task<ProviderUserResponseModel> Get([FromRoute] Guid providerId, Guid id)
    {
        var providerUser = await _providerUserRepository.GetByIdAsync(id);
        if (providerUser == null || providerUser.ProviderId != providerId)
        {
            throw new NotFoundException();
        }

        return new ProviderUserResponseModel(providerUser);
    }

    [HttpGet("")]
    [Authorize<ManageProviderUsersRequirement>]
    public async Task<ListResponseModel<ProviderUserUserDetailsResponseModel>> GetAll([FromRoute] Guid providerId)
    {
        var providerUsers = await _providerUserRepository.GetManyDetailsByProviderAsync(providerId);
        var responses = providerUsers.Select(o => new ProviderUserUserDetailsResponseModel(o));
        return new ListResponseModel<ProviderUserUserDetailsResponseModel>(responses);
    }

    [HttpPost("invite")]
    [Authorize<ManageProviderUsersRequirement>]
    public async Task Invite([FromRoute] Guid providerId, [FromBody] ProviderUserInviteRequestModel model)
    {
        var invite = ProviderUserInviteFactory.CreateInitialInvite(model.Emails, model.Type.Value,
            _currentUserContext.UserId, providerId);
        await _providerService.InviteUserAsync(invite);
    }

    [HttpPost("reinvite")]
    [Authorize<ManageProviderUsersRequirement>]
    public async Task<ListResponseModel<ProviderUserBulkResponseModel>> BulkReinvite([FromRoute] Guid providerId, [FromBody] ProviderUserBulkRequestModel model)
    {
        var invite = ProviderUserInviteFactory.CreateReinvite(model.Ids, _currentUserContext.UserId, providerId);
        var result = await _providerService.ResendInvitesAsync(invite);
        return new ListResponseModel<ProviderUserBulkResponseModel>(
            result.Select(t => new ProviderUserBulkResponseModel(t.Item1.Id, t.Item2)));
    }

    [HttpPost("{id:guid}/reinvite")]
    [Authorize<ManageProviderUsersRequirement>]
    public async Task Reinvite([FromRoute] Guid providerId, Guid id)
    {
        var invite = ProviderUserInviteFactory.CreateReinvite(new[] { id },
            _currentUserContext.UserId, providerId);
        await _providerService.ResendInvitesAsync(invite);
    }

    [HttpPost("{id:guid}/accept")]
    [NoopAuthorize]
    public async Task Accept([FromRoute] Guid providerId, Guid id, [FromBody] ProviderUserAcceptRequestModel model)
    {
        var user = await _userService.GetUserByPrincipalAsync(User);
        if (user == null)
        {
            throw new UnauthorizedAccessException();
        }

        await _providerService.AcceptUserAsync(id, user, model.Token);
    }

    [HttpPost("{id:guid}/confirm")]
    [Authorize<ManageProviderUsersRequirement>]
    public async Task Confirm([FromRoute] Guid providerId, Guid id, [FromBody] ProviderUserConfirmRequestModel model)
    {
        var userId = _currentUserContext.UserId;
        await _providerService.ConfirmUsersAsync(providerId, new Dictionary<Guid, string> { [id] = model.Key }, userId);
    }

    [HttpPost("confirm")]
    [Authorize<ManageProviderUsersRequirement>]
    public async Task<ListResponseModel<ProviderUserBulkResponseModel>> BulkConfirm([FromRoute] Guid providerId,
        [FromBody] ProviderUserBulkConfirmRequestModel model)
    {
        var userId = _currentUserContext.UserId;
        var results = await _providerService.ConfirmUsersAsync(providerId, model.ToDictionary(), userId);

        return new ListResponseModel<ProviderUserBulkResponseModel>(results.Select(r =>
            new ProviderUserBulkResponseModel(r.Item1.Id, r.Item2)));
    }

    [HttpPost("public-keys")]
    [Authorize<ManageProviderUsersRequirement>]
    public async Task<ListResponseModel<ProviderUserPublicKeyResponseModel>> UserPublicKeys([FromRoute] Guid providerId, [FromBody] ProviderUserBulkRequestModel model)
    {
        var result = await _providerUserRepository.GetManyPublicKeysByProviderUserAsync(providerId, model.Ids);
        var responses = result.Select(r => new ProviderUserPublicKeyResponseModel(r.Id, r.UserId, r.PublicKey)).ToList();
        return new ListResponseModel<ProviderUserPublicKeyResponseModel>(responses);
    }

    [HttpPut("{id:guid}")]
    [Authorize<ManageProviderUsersRequirement>]
    public async Task Put([FromRoute] Guid providerId, Guid id, [FromBody] ProviderUserUpdateRequestModel model)
    {
        var providerUser = await _providerUserRepository.GetByIdAsync(id);
        if (providerUser == null || providerUser.ProviderId != providerId)
        {
            throw new NotFoundException();
        }

        var userId = _currentUserContext.UserId;
        await _providerService.SaveUserAsync(model.ToProviderUser(providerUser), userId);
    }

    [HttpDelete("{id:guid}")]
    [Authorize<ManageProviderUsersRequirement>]
    public async Task Delete([FromRoute] Guid providerId, Guid id)
    {
        var userId = _currentUserContext.UserId;
        await _providerService.DeleteUsersAsync(providerId, new[] { id }, userId);
    }

    [HttpDelete("")]
    [Authorize<ManageProviderUsersRequirement>]
    public async Task<ListResponseModel<ProviderUserBulkResponseModel>> BulkDelete([FromRoute] Guid providerId, [FromBody] ProviderUserBulkRequestModel model)
    {
        var userId = _currentUserContext.UserId;
        var result = await _providerService.DeleteUsersAsync(providerId, model.Ids, userId);
        return new ListResponseModel<ProviderUserBulkResponseModel>(result.Select(r =>
            new ProviderUserBulkResponseModel(r.Item1.Id, r.Item2)));
    }
}
