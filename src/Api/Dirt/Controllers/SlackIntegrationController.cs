using System.Text.Json;
using Bit.Api.Dirt.Models.Request;
using Bit.Api.Dirt.Models.Response;
using Bit.Api.Dirt.Utilities;
using Bit.Core;
using Bit.Core.Context;
using Bit.Core.Dirt.Entities;
using Bit.Core.Dirt.Enums;
using Bit.Core.Dirt.Models.Data.EventIntegrations;
using Bit.Core.Dirt.Repositories;
using Bit.Core.Dirt.Services;
using Bit.Core.Exceptions;
using Bit.Core.Settings;
using Bit.Core.Tokens;
using Bitwarden.Server.Sdk.Features;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bit.Api.Dirt.Controllers;

[Route("organizations")]
[Authorize("Application")]
public class SlackIntegrationController(
    ICurrentContext currentContext,
    IOrganizationIntegrationRepository integrationRepository,
    ISlackService slackService,
    IGlobalSettings globalSettings,
    IDataProtectorTokenFactory<IntegrationOAuthStateTokenable> stateFactory,
    IIntegrationOAuthNonceStore nonceStore,
    TimeProvider timeProvider) : Controller
{
    [RequireFeature(FeatureFlagKeys.EventManagementForSlack)]
    [HttpGet("{organizationId:guid}/integrations/slack/redirect")]
    public async Task<OrganizationIntegrationOAuthRedirectResponseModel> RedirectAsync(Guid organizationId)
    {
        if (!await currentContext.OrganizationOwner(organizationId))
        {
            throw new NotFoundException();
        }

        string? callbackUrl = BuildCallbackUrl();
        if (string.IsNullOrEmpty(callbackUrl))
        {
            throw new BadRequestException("Unable to build callback Url");
        }

        var integrations = await integrationRepository.GetManyByOrganizationAsync(organizationId);
        var integration = integrations.FirstOrDefault(i => i.Type == IntegrationType.Slack);

        if (integration is null)
        {
            // No slack integration exists, create Initiated version
            integration = await integrationRepository.CreateAsync(new OrganizationIntegration
            {
                OrganizationId = organizationId,
                Type = IntegrationType.Slack,
                Configuration = null,
            });
        }
        else if (integration.Configuration is not null)
        {
            // A Completed (fully configured) Slack integration already exists, throw to prevent overriding
            throw new BadRequestException("There already exists a Slack integration for this organization");

        } // An Initiated slack integration exits, re-use it and kick off a new OAuth flow

        // Issuing a new nonce invalidates any state handed out by an earlier redirect
        var nonce = await nonceStore.IssueAsync(integration.Id);
        var state = stateFactory.Protect(new IntegrationOAuthStateTokenable(integration, nonce, timeProvider));
        var redirectUrl = slackService.GetRedirectUrl(
            callbackUrl: callbackUrl,
            state: state
        );

        if (string.IsNullOrEmpty(redirectUrl))
        {
            throw new NotFoundException();
        }

        return new OrganizationIntegrationOAuthRedirectResponseModel(redirectUrl);
    }

    /// <summary>
    /// The OAuth callback Slack sends the browser to. It's a top-level navigation, so no bearer token is present and
    /// the endpoint is anonymous. It only validates the state and hands the code to the web vault, which finishes
    /// the setup through <see cref="CompleteAsync"/> as an authenticated Organization Owner.
    /// </summary>
    [HttpGet("integrations/slack/create", Name = "SlackIntegration_Create")]
    [AllowAnonymous]
    public async Task<IActionResult> CreateAsync(
        [FromQuery] string? code,
        [FromQuery] string? state,
        [FromQuery] string? error)
    {
        var (_, integration) = await GetIntegrationForStateAsync(state);

        if (integration.Configuration is not null)
        {
            return RedirectToVault(integration, IntegrationOAuthCallbackRedirect.AlreadyConnected);
        }

        // Slack returns "error" instead of "code" when the user declines consent
        if (!string.IsNullOrEmpty(error) || string.IsNullOrEmpty(code))
        {
            return RedirectToVault(integration, IntegrationOAuthCallbackRedirect.Canceled);
        }

        return Redirect(IntegrationOAuthCallbackRedirect.BuildAuthorizedUrl(
            globalSettings, integration.OrganizationId, IntegrationType.Slack, code, state!));
    }

    [HttpPost("{organizationId:guid}/integrations/slack/complete")]
    public async Task<OrganizationIntegrationOAuthCompleteResponseModel> CompleteAsync(
        Guid organizationId,
        [FromBody] OrganizationIntegrationOAuthCompleteRequestModel model)
    {
        // Binds completion to an owner of the org the state was issued for, so a state sent to someone else is useless
        if (!await currentContext.OrganizationOwner(organizationId))
        {
            throw new NotFoundException();
        }

        var (oAuthState, integration) = await GetIntegrationForStateAsync(model.State);
        if (integration.OrganizationId != organizationId)
        {
            throw new NotFoundException();
        }

        if (integration.Configuration is not null)
        {
            return new OrganizationIntegrationOAuthCompleteResponseModel(IntegrationOAuthCallbackRedirect.AlreadyConnected);
        }

        // Each state can be redeemed once, whatever the outcome, so a leaked state cannot be replayed
        if (!await nonceStore.TryConsumeAsync(integration.Id, oAuthState.Nonce))
        {
            throw new NotFoundException();
        }

        // Slack requires the same redirect URI the authorize request used
        string? callbackUrl = BuildCallbackUrl();
        if (string.IsNullOrEmpty(callbackUrl))
        {
            return new OrganizationIntegrationOAuthCompleteResponseModel(IntegrationOAuthCallbackRedirect.Failed);
        }

        var token = await slackService.ObtainTokenViaOAuth(model.Code, callbackUrl);
        if (string.IsNullOrEmpty(token))
        {
            return new OrganizationIntegrationOAuthCompleteResponseModel(IntegrationOAuthCallbackRedirect.Failed);
        }

        integration.Configuration = JsonSerializer.Serialize(new SlackIntegration(token));
        integration.ClearDisabled();
        await integrationRepository.UpsertAsync(integration);

        return new OrganizationIntegrationOAuthCompleteResponseModel(IntegrationOAuthCallbackRedirect.Success);
    }

    /// <summary>
    /// Unprotects the OAuth state and fetches the Initiated integration it was issued for.
    /// </summary>
    /// <exception cref="NotFoundException">The state is missing, invalid, expired, or doesn't match a Slack integration.</exception>
    private async Task<(IntegrationOAuthStateTokenable OAuthState, OrganizationIntegration Integration)>
        GetIntegrationForStateAsync(string? state)
    {
        // The state is protected server-side, so a valid one could only have come from RedirectAsync
        if (string.IsNullOrEmpty(state) ||
            !stateFactory.TryUnprotect(state, out var oAuthState) ||
            !oAuthState.Valid ||
            oAuthState.Type != IntegrationType.Slack)
        {
            throw new NotFoundException();
        }

        var integration = await integrationRepository.GetByIdAsync(oAuthState.IntegrationId);
        if (integration is null || !oAuthState.IsValidFor(integration))
        {
            throw new NotFoundException();
        }

        return (oAuthState, integration);
    }

    private RedirectResult RedirectToVault(OrganizationIntegration integration, string result) =>
        Redirect(IntegrationOAuthCallbackRedirect.BuildUrl(
            globalSettings, integration.OrganizationId, IntegrationType.Slack, result));

    /// <summary>
    /// Builds the OAuth callback URL from the configured API base URL rather than the incoming request.
    /// In cloud, TLS terminates before the request reaches the API, so the request scheme is "http" and
    /// Slack rejects the redirect URI. Self-hosted instances also need the "/api" prefix that the
    /// reverse proxy strips before the request reaches the API.
    /// </summary>
    private string? BuildCallbackUrl()
    {
        var apiBaseUrl = globalSettings.BaseServiceUri.Api;
        var callbackPath = Url.RouteUrl(routeName: "SlackIntegration_Create", values: null);
        if (string.IsNullOrEmpty(apiBaseUrl) || string.IsNullOrEmpty(callbackPath))
        {
            return null;
        }

        return $"{apiBaseUrl.TrimEnd('/')}{callbackPath}";
    }
}
