#nullable enable

using Bit.Api.Models.Response;
using Bit.Api.SecretsManager.Models.Request;
using Bit.Api.SecretsManager.Models.Response;
using Bit.Core;
using Bit.Core.Context;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.SecretsManager.AuthorizationRequirements;
using Bit.Core.SecretsManager.Commands.TrustPolicies.Interfaces;
using Bit.Core.SecretsManager.Entities;
using Bit.Core.SecretsManager.Queries.TrustPolicies.Interfaces;
using Bit.Core.SecretsManager.Repositories;
using Bit.Core.Services;
using Bit.Core.Settings;
using Bitwarden.Server.Sdk.Features;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bit.Api.SecretsManager.Controllers;

[Authorize("secrets")]
[RequireFeature(FeatureFlagKeys.SmOidcWorkloadIdentity)]
[Route("service-accounts/{serviceAccountId}/trust-policies")]
public class ServiceAccountTrustPoliciesController : Controller
{
    private readonly IAuthorizationService _authorizationService;
    private readonly IServiceAccountRepository _serviceAccountRepository;
    private readonly IGetServiceAccountTrustPoliciesQuery _getTrustPoliciesQuery;
    private readonly ICreateServiceAccountTrustPolicyCommand _createTrustPolicyCommand;
    private readonly IDeleteServiceAccountTrustPolicyCommand _deleteTrustPolicyCommand;
    private readonly IGlobalSettings _globalSettings;
    private readonly IUserService _userService;
    private readonly IEventService _eventService;
    private readonly ICurrentContext _currentContext;

    public ServiceAccountTrustPoliciesController(
        IAuthorizationService authorizationService,
        IServiceAccountRepository serviceAccountRepository,
        IGetServiceAccountTrustPoliciesQuery getTrustPoliciesQuery,
        ICreateServiceAccountTrustPolicyCommand createTrustPolicyCommand,
        IDeleteServiceAccountTrustPolicyCommand deleteTrustPolicyCommand,
        IGlobalSettings globalSettings,
        IUserService userService,
        IEventService eventService,
        ICurrentContext currentContext)
    {
        _authorizationService = authorizationService;
        _serviceAccountRepository = serviceAccountRepository;
        _getTrustPoliciesQuery = getTrustPoliciesQuery;
        _createTrustPolicyCommand = createTrustPolicyCommand;
        _deleteTrustPolicyCommand = deleteTrustPolicyCommand;
        _globalSettings = globalSettings;
        _userService = userService;
        _eventService = eventService;
        _currentContext = currentContext;
    }

    [HttpGet]
    public async Task<ListResponseModel<ServiceAccountTrustPolicyResponseModel>> ListAsync(
        [FromRoute] Guid serviceAccountId)
    {
        var serviceAccount = await AuthorizeWriteAsync(serviceAccountId);
        var policies = await _getTrustPoliciesQuery.GetByServiceAccountAsync(serviceAccount);
        return new ListResponseModel<ServiceAccountTrustPolicyResponseModel>(
            policies.Select(p => new ServiceAccountTrustPolicyResponseModel(p)));
    }

    [HttpPost]
    public async Task<ServiceAccountTrustPolicyResponseModel> CreateAsync(
        [FromRoute] Guid serviceAccountId,
        [FromBody] ServiceAccountTrustPolicyCreateRequestModel request)
    {
        var serviceAccount = await AuthorizeWriteAsync(serviceAccountId);
        var policy = await _createTrustPolicyCommand.CreateAsync(serviceAccount, request.Name, request.IssuerUrl,
            request.Template, request.Namespace, request.ServiceAccount);
        await LogEventAsync(serviceAccount, EventType.ServiceAccount_TrustPolicy_Created);
        return new ServiceAccountTrustPolicyResponseModel(policy);
    }

    [HttpDelete("{trustPolicyId}")]
    public async Task DeleteAsync([FromRoute] Guid serviceAccountId, [FromRoute] Guid trustPolicyId)
    {
        var serviceAccount = await AuthorizeWriteAsync(serviceAccountId);
        await _deleteTrustPolicyCommand.DeleteAsync(serviceAccount, trustPolicyId);
        await LogEventAsync(serviceAccount, EventType.ServiceAccount_TrustPolicy_Deleted);
    }

    // The event row carries the acting user and the service account; the trust policy is not recorded on it.
    private async Task LogEventAsync(ServiceAccount serviceAccount, EventType type)
    {
        var userId = _userService.GetProperUserId(User)!.Value;
        await _eventService.LogServiceAccountEventAsync(userId, [serviceAccount], type,
            _currentContext.IdentityClientType);
    }

    /// <summary>
    /// Cloud only. Requires Write on the service account; every denial is reported as NotFound.
    /// </summary>
    private async Task<ServiceAccount> AuthorizeWriteAsync(Guid serviceAccountId)
    {
        if (_globalSettings.SelfHosted)
        {
            throw new NotFoundException();
        }

        var serviceAccount = await _serviceAccountRepository.GetByIdAsync(serviceAccountId);
        if (serviceAccount == null)
        {
            throw new NotFoundException();
        }

        var result = await _authorizationService.AuthorizeAsync(User, serviceAccount, ServiceAccountOperations.Update);
        if (!result.Succeeded)
        {
            throw new NotFoundException();
        }

        return serviceAccount;
    }
}
