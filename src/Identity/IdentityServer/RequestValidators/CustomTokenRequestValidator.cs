using System.Diagnostics;
using System.Security.Claims;
using System.Text.Json;
using Bit.Core;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies;
using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Identity;
using Bit.Core.Auth.IdentityServer;
using Bit.Core.Auth.Models.Data;
using Bit.Core.Auth.Repositories;
using Bit.Core.Auth.UserFeatures.Devices.Interfaces;
using Bit.Core.Auth.UserFeatures.TwoFactorAuth;
using Bit.Core.Context;
using Bit.Core.Entities;
using Bit.Core.KeyManagement.Queries.Interfaces;
using Bit.Core.Platform.Installations;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Core.Settings;
using Duende.IdentityModel;
using Duende.IdentityServer.Extensions;
using Duende.IdentityServer.Validation;
using Microsoft.AspNetCore.Identity;

namespace Bit.Identity.IdentityServer.RequestValidators;

public class CustomTokenRequestValidator : BaseRequestValidator<CustomTokenRequestValidationContext>,
    ICustomTokenRequestValidator
{
    private readonly UserManager<User> _userManager;
    private readonly IUpdateInstallationCommand _updateInstallationCommand;
    private readonly IOrganizationUserRepository _organizationUserRepository;
    private readonly Version _denyLegacyUserMinimumVersion = new(Constants.DenyLegacyUserMinimumVersion);

    public CustomTokenRequestValidator(
        UserManager<User> userManager,
        IUserService userService,
        IEventService eventService,
        IDeviceValidator deviceValidator,
        ITwoFactorAuthenticationValidator twoFactorAuthenticationValidator,
        ISsoRequestValidator ssoRequestValidator,
        ILogger<CustomTokenRequestValidator> logger,
        ICurrentContext currentContext,
        GlobalSettings globalSettings,
        IUserRepository userRepository,
        Bitwarden.Server.Sdk.Features.IFeatureService featureService,
        ISsoConfigRepository ssoConfigRepository,
        IUserDecryptionOptionsBuilder userDecryptionOptionsBuilder,
        IUpdateInstallationCommand updateInstallationCommand,
        IPolicyRequirementQuery policyRequirementQuery,
        IAuthRequestRepository authRequestRepository,
        IMailService mailService,
        IUserAccountKeysQuery userAccountKeysQuery,
        IClientVersionValidator clientVersionValidator,
        IUpdateDeviceLastActivityCommand updateDeviceLastActivityCommand,
        IIssueTwoFactorRememberTokenCommand issueTwoFactorRememberTokenCommand,
        IOrganizationUserRepository organizationUserRepository)
        : base(
            userManager,
            userService,
            eventService,
            deviceValidator,
            twoFactorAuthenticationValidator,
            ssoRequestValidator,
            logger,
            currentContext,
            globalSettings,
            userRepository,
            featureService,
            ssoConfigRepository,
            userDecryptionOptionsBuilder,
            policyRequirementQuery,
            authRequestRepository,
            mailService,
            userAccountKeysQuery,
            clientVersionValidator,
            updateDeviceLastActivityCommand,
            issueTwoFactorRememberTokenCommand)
    {
        _userManager = userManager;
        _updateInstallationCommand = updateInstallationCommand;
        _organizationUserRepository = organizationUserRepository;
    }

    // NOTE: Feature flags with progressive rollout (device-keyed or user-keyed) cannot be
    // evaluated from inside this validator without first populating CurrentContext.UserId /
    // CurrentContext.DeviceIdentifier. CurrentContextMiddleware reads only /connect/token
    // headers, which carry neither value, so LaunchDarkly cannot bucket these flags unless code
    // first sets both values manually from the validated refresh-token Subject claims.
    public async Task ValidateAsync(CustomTokenRequestValidationContext context)
    {
        Debug.Assert(context.Result is not null);

        if (context.Result.ValidatedRequest.GrantType == "refresh_token")
        {
            // Force legacy users to the web for migration
            if (await _userService.IsLegacyUser(GetSubject(context)?.GetSubjectId()) &&
                (context.Result.ValidatedRequest.ClientId != "web" || CurrentContext.ClientVersion >= _denyLegacyUserMinimumVersion))
            {
                await FailAuthForLegacyUserAsync(null, context);
                return;
            }

            await TryUpdateDeviceLastActivityForRefreshAsync(context);
        }

        // Every token request that passes IdentityServer's own grant validation reaches this validator. Only SSO
        // (authorization_code) and user API key (client_credentials) logins are validated as user logins here; every
        // other request returns early.
        string[] allowedGrantTypes = ["authorization_code", "client_credentials"];
        string clientId = context.Result.ValidatedRequest.ClientId;
        if (!allowedGrantTypes.Contains(context.Result.ValidatedRequest.GrantType)
            || clientId.StartsWith("organization")
            || clientId.StartsWith("installation")
            || clientId.StartsWith("internal")
            || context.Result.ValidatedRequest.Client.AllowedScopes.Contains(ApiScopes.ApiSecrets)
            || context.Result.ValidatedRequest.Client.AllowedScopes.Contains(ApiScopes.ApiPamCredentialRotation))
        {
            if (context.Result.ValidatedRequest.Client.Properties.TryGetValue("encryptedPayload", out var payload) &&
                !string.IsNullOrWhiteSpace(payload))
            {
                context.Result.CustomResponse = new Dictionary<string, object> { { "encrypted_payload", payload } };

            }
            if (context.Result.ValidatedRequest.ClientId.StartsWith("installation"))
            {
                await RecordActivityForInstallation(clientId.Split(".")[1]);
            }
            return;
        }
        await ValidateAsync(context, context.Result.ValidatedRequest, new CustomValidatorRequestContext { });
    }

    protected async override Task<bool> ValidateContextAsync(CustomTokenRequestValidationContext context,
        CustomValidatorRequestContext validatorContext)
    {
        Debug.Assert(context.Result is not null);
        var email = context.Result.ValidatedRequest.Subject?.GetDisplayName()
                    ?? context.Result.ValidatedRequest.ClientClaims
                        ?.FirstOrDefault(claim => claim.Type == JwtClaimTypes.Email)?.Value;
        if (!string.IsNullOrWhiteSpace(email))
        {
            validatorContext.User = await _userManager.FindByEmailAsync(email);
        }
        return validatorContext.User != null;
    }

    protected override Task SetSuccessResult(CustomTokenRequestValidationContext context, User user,
        List<Claim> claims, Dictionary<string, object> customResponse)
    {
        Debug.Assert(context.Result is not null);
        context.Result.CustomResponse = customResponse;
        if (claims?.Any() ?? false)
        {
            AddClaimsToNewAccessToken(context.Result.ValidatedRequest, claims);
        }

        if (context.Result.CustomResponse == null || user.MasterPassword != null)
        {
            return Task.CompletedTask;
        }

        // KeyConnector responses below

        // Apikey login
        if (context.Result.ValidatedRequest.GrantType == "client_credentials")
        {
            if (user.UsesKeyConnector)
            {
                // KeyConnectorUrl is configured in the CLI client, we just need to tell the client to use it
                context.Result.CustomResponse["ApiUseKeyConnector"] = true;
            }
        }

        return Task.CompletedTask;
    }

    /// <remarks>
    /// A user API key (client_credentials) login has no <c>organizationId</c> claim, so the base resolution finds no
    /// SSO configuration. Behind <see cref="FeatureFlagKeys.SM1269_ApiKeyDecryptionOptions"/> a Key Connector user's
    /// configuration is resolved from their organization membership instead, so the response carries the same
    /// <c>KeyConnectorOption</c> an SSO login would.
    /// </remarks>
    protected override async Task<SsoConfig?> GetDecryptionSsoConfigAsync(
        CustomTokenRequestValidationContext context, User user)
    {
        Debug.Assert(context.Result is not null);
        var ssoConfig = await base.GetDecryptionSsoConfigAsync(context, user);
        if (ssoConfig != null ||
            context.Result.ValidatedRequest.GrantType != "client_credentials" ||
            !user.UsesKeyConnector ||
            !_featureService.IsEnabled(FeatureFlagKeys.SM1269_ApiKeyDecryptionOptions))
        {
            return ssoConfig;
        }

        return await GetKeyConnectorSsoConfigAsync(user);
    }

    /// <remarks>
    /// The user API key must never release device-encrypted keys: trusted device encryption orgs gate key release on
    /// their IdP, and an API key login bypasses it.
    /// </remarks>
    protected override bool AllowsTrustedDeviceDecryption(CustomTokenRequestValidationContext context)
    {
        Debug.Assert(context.Result is not null);
        return context.Result.ValidatedRequest.GrantType != "client_credentials";
    }

    private SsoConfigurationData? TryDeserializeSsoConfigurationData(Guid organizationId, string data)
    {
        try
        {
            return SsoConfigurationData.Deserialize(data);
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex,
                "Skipping unreadable SSO configuration data for organization {OrganizationId} during API key login.",
                organizationId);
            return null;
        }
    }

    /// <summary>
    /// Finds the SSO configuration of the user's Key Connector organization.
    /// </summary>
    private async Task<SsoConfig?> GetKeyConnectorSsoConfigAsync(User user)
    {
        var memberships = await _organizationUserRepository.GetManyConfirmedAcceptedDetailsByUserAsync(user.Id);
        var organizationIds = memberships
            .Where(m => m is { Enabled: true, UseSso: true, SsoEnabled: true } && !string.IsNullOrWhiteSpace(m.SsoConfig))
            .Select(m => (m.OrganizationId, Data: TryDeserializeSsoConfigurationData(m.OrganizationId, m.SsoConfig!)))
            .Where(m => m.Data != null &&
                        m.Data.MemberDecryptionType == MemberDecryptionType.KeyConnector &&
                        !string.IsNullOrEmpty(m.Data.KeyConnectorUrl))
            .Select(m => m.OrganizationId)
            .Distinct()
            .ToList();

        // Key Connector requires the single organization policy, so more than one match means the memberships are
        // inconsistent; returning nothing avoids choosing a Key Connector URL arbitrarily.
        if (organizationIds.Count != 1)
        {
            if (organizationIds.Count > 1)
            {
                _logger.LogWarning(
                    "User {UserId} has {Count} Key Connector organizations; omitting decryption options for API key login.",
                    user.Id, organizationIds.Count);
            }

            return null;
        }

        var ssoConfig = await SsoConfigRepository.GetByOrganizationIdAsync(organizationIds[0]);
        return ssoConfig is { Enabled: true } ? ssoConfig : null;
    }

    /// <summary>
    /// Adds the claims to the access token issued for this request.
    /// </summary>
    /// <remarks>
    /// The grant is already validated when this validator runs, so this method can only add to the request's existing
    /// subject, if any.
    /// <list type="bullet">
    ///   <item>
    ///     With a subject: the claims go on the subject, which IdentityServer stores with any refresh token. Only claim
    ///     types in <see cref="Claims.UserIdentityClaimTypes"/> carry over to the access token, at issuance and on
    ///     refresh. Today, this applies only to the SSO authorization_code flow.
    ///   </item>
    ///   <item>
    ///     Without a subject: the claims go out as client claims, on this request's access token only. Today, this
    ///     applies only to the user API key client_credentials flow.
    ///   </item>
    /// </list>
    /// </remarks>
    private static void AddClaimsToNewAccessToken(ValidatedTokenRequest request, List<Claim> claims)
    {
        if (request.Subject?.Identity is ClaimsIdentity subjectIdentity)
        {
            subjectIdentity.AddClaims(claims);
            return;
        }

        request.Client.AlwaysSendClientClaims = true;
        request.Client.ClientClaimsPrefix = string.Empty;
        foreach (var claim in claims)
        {
            request.ClientClaims.Add(claim);
        }
    }

    protected override ClaimsPrincipal? GetSubject(CustomTokenRequestValidationContext context)
    {
        Debug.Assert(context.Result is not null);
        return context.Result.ValidatedRequest.Subject;
    }

    [Obsolete("Consider using SetGrantValidationErrorResult instead.")]
    protected override void SetTwoFactorResult(CustomTokenRequestValidationContext context,
        Dictionary<string, object> customResponse)
    {
        Debug.Assert(context.Result is not null);
        context.Result.Error = "invalid_grant";
        context.Result.ErrorDescription = "Two factor required.";
        context.Result.IsError = true;
        context.Result.CustomResponse = customResponse;
    }

    [Obsolete("Consider using SetGrantValidationErrorResult instead.")]
    protected override void SetErrorResult(CustomTokenRequestValidationContext context,
        Dictionary<string, object> customResponse)
    {
        Debug.Assert(context.Result is not null);
        context.Result.Error = "invalid_grant";
        context.Result.IsError = true;
        context.Result.CustomResponse = customResponse;
    }

    protected override void SetValidationErrorResult(
        CustomTokenRequestValidationContext context, CustomValidatorRequestContext requestContext)
    {
        Debug.Assert(context.Result is not null);
        context.Result.Error = requestContext.ValidationErrorResult.Error;
        context.Result.IsError = requestContext.ValidationErrorResult.IsError;
        context.Result.ErrorDescription = requestContext.ValidationErrorResult.ErrorDescription;
        context.Result.CustomResponse = requestContext.CustomResponse;
    }

    private async Task TryUpdateDeviceLastActivityForRefreshAsync(CustomTokenRequestValidationContext context)
    {
        Debug.Assert(context.Result is not null);
        try
        {
            var subject = context.Result.ValidatedRequest.Subject;
            var rawIdentifier = subject?.FindFirstValue(Claims.Device);
            // Defensive: the `device` claim is always populated from a non-empty server-known
            // string at issuance (see BaseRequestValidator.BuildSubjectClaims). The normalizer
            // guards an invariant rather than a known failure mode.
            var identifier = string.IsNullOrWhiteSpace(rawIdentifier) ? null : rawIdentifier;
            var userIdString = subject?.FindFirstValue(JwtClaimTypes.Subject);
            Guid.TryParse(userIdString, out var userId);

            if (identifier is null || userId == Guid.Empty)
            {
                return;
            }

            var clientVersion = CurrentContext.ClientVersion?.ToString();
            await _updateDeviceLastActivityCommand.UpdateByIdentifierAndUserIdAsync(identifier, userId, clientVersion);
        }
        catch (Exception e)
        {
            // Log and swallow exceptions from this non-critical update, as we don't want to fail logins
            // due to issues updating the device's last-activity state (LastActivityDate / ClientVersion).
            _logger.LogWarning(e, "Failed to update device last activity for device with identifier {DeviceIdentifier}.",
                context.Result.ValidatedRequest.Subject?.FindFirstValue(Claims.Device));
        }
    }

    /// <summary>
    /// To help mentally separate organizations that self host from abandoned
    /// organizations we hook in to the token refresh event for installations
    /// to write a simple `DateTime.Now` to the database.
    /// </summary>
    /// <remarks>
    /// This works well because installations don't phone home very often.
    /// Currently self hosted installations only refresh tokens every 24
    /// hours or so for the sake of hooking in to cloud's push relay service.
    /// If installations ever start refreshing tokens more frequently we may need to
    /// adjust this to avoid making a bunch of unnecessary database calls!
    /// </remarks>
    private async Task RecordActivityForInstallation(string? installationIdString)
    {
        if (!Guid.TryParse(installationIdString, out var installationId))
        {
            return;
        }
        await _updateInstallationCommand.UpdateLastActivityDateAsync(installationId);
    }
}
