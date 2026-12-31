using System.Security.Claims;
using Bit.Core;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.InviteUsers;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.InviteUsers.Models;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.JitProvisioning;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies;
using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models;
using Bit.Core.Auth.Models.Business.Tokenables;
using Bit.Core.Auth.Models.Data;
using Bit.Core.Auth.Repositories;
using Bit.Core.Auth.UserFeatures.Registration;
using Bit.Core.Billing.Organizations;
using Bit.Core.Billing.Organizations.Commands;
using Bit.Core.Billing.Organizations.Models;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Models.Api;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Core.Settings;
using Bit.Core.Tokens;
using Bit.Core.Utilities;
using Bit.Sso.Exceptions;
using Bit.Sso.Models;
using Bit.Sso.Utilities;
using Bit.Sso.Utilities.Saml2;
using Bitwarden.Server.Sdk.Features;
using Duende.IdentityModel;
using Duende.IdentityServer;
using Duende.IdentityServer.Services;
using Duende.IdentityServer.Stores;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using AuthenticationSchemes = Bit.Core.Auth.IdentityServer.AuthenticationSchemes;
using DIM = Duende.IdentityServer.Models;

namespace Bit.Sso.Controllers;

public class AccountController : Controller
{
    private readonly IAuthenticationSchemeProvider _schemeProvider;
    private readonly IClientStore _clientStore;

    private readonly IIdentityServerInteractionService _interaction;
    private readonly ILogger<AccountController> _logger;
    private readonly IOrganizationRepository _organizationRepository;
    private readonly IOrganizationUserRepository _organizationUserRepository;
    private readonly IOrganizationService _organizationService;
    private readonly ISsoConfigRepository _ssoConfigRepository;
    private readonly ISsoUserRepository _ssoUserRepository;
    private readonly IUserRepository _userRepository;
    private readonly IPolicyQuery _policyQuery;
    private readonly IUserService _userService;
    private readonly II18nService _i18nService;
    private readonly UserManager<User> _userManager;
    private readonly IGlobalSettings _globalSettings;
    private readonly Core.Services.IEventService _eventService;
    private readonly IDataProtectorTokenFactory<SsoTokenable> _dataProtector;
    private readonly IOrganizationDomainRepository _organizationDomainRepository;
    private readonly IRegisterUserCommand _registerUserCommand;
    private readonly ISendOrganizationInvitesCommand _sendOrganizationInvitesCommand;
    private readonly IReservePrivilegedControlsSeatsCommand _reservePrivilegedControlsSeatsCommand;
    private readonly ISendPrivilegedControlsSeatNeededEmailCommand _sendPrivilegedControlsSeatNeededEmailCommand;
    private readonly IJitProvisionOrganizationUserCommand _jitProvisionOrganizationUserCommand;
    private readonly IFeatureService _featureService;

    public AccountController(
        IAuthenticationSchemeProvider schemeProvider,
        IClientStore clientStore,
        IIdentityServerInteractionService interaction,
        ILogger<AccountController> logger,
        IOrganizationRepository organizationRepository,
        IOrganizationUserRepository organizationUserRepository,
        IOrganizationService organizationService,
        ISsoConfigRepository ssoConfigRepository,
        ISsoUserRepository ssoUserRepository,
        IUserRepository userRepository,
        IPolicyQuery policyQuery,
        IUserService userService,
        II18nService i18nService,
        UserManager<User> userManager,
        IGlobalSettings globalSettings,
        Core.Services.IEventService eventService,
        IDataProtectorTokenFactory<SsoTokenable> dataProtector,
        IOrganizationDomainRepository organizationDomainRepository,
        IRegisterUserCommand registerUserCommand,
        ISendOrganizationInvitesCommand sendOrganizationInvitesCommand,
        IReservePrivilegedControlsSeatsCommand reservePrivilegedControlsSeatsCommand,
        ISendPrivilegedControlsSeatNeededEmailCommand sendPrivilegedControlsSeatNeededEmailCommand,
        IJitProvisionOrganizationUserCommand jitProvisionOrganizationUserCommand,
        IFeatureService featureService)
    {
        _schemeProvider = schemeProvider;
        _clientStore = clientStore;
        _interaction = interaction;
        _logger = logger;
        _organizationRepository = organizationRepository;
        _organizationUserRepository = organizationUserRepository;
        _organizationService = organizationService;
        _userRepository = userRepository;
        _ssoConfigRepository = ssoConfigRepository;
        _ssoUserRepository = ssoUserRepository;
        _policyQuery = policyQuery;
        _userService = userService;
        _i18nService = i18nService;
        _userManager = userManager;
        _eventService = eventService;
        _globalSettings = globalSettings;
        _dataProtector = dataProtector;
        _organizationDomainRepository = organizationDomainRepository;
        _registerUserCommand = registerUserCommand;
        _sendOrganizationInvitesCommand = sendOrganizationInvitesCommand;
        _reservePrivilegedControlsSeatsCommand = reservePrivilegedControlsSeatsCommand;
        _sendPrivilegedControlsSeatNeededEmailCommand = sendPrivilegedControlsSeatNeededEmailCommand;
        _jitProvisionOrganizationUserCommand = jitProvisionOrganizationUserCommand;
        _featureService = featureService;
    }

    [HttpGet]
    public async Task<IActionResult> PreValidateAsync(string domainHint)
    {
        try
        {
            // Validate domain_hint provided
            if (string.IsNullOrWhiteSpace(domainHint))
            {
                _logger.LogError(new ArgumentException("domainHint is required."), "domainHint not specified.");
                return InvalidJson("SsoInvalidIdentifierError");
            }

            // Validate organization exists from domain_hint
            var organization = await _organizationRepository.GetByIdentifierAsync(domainHint);
            if (organization is not { UseSso: true })
            {
                _logger.LogError("Organization not configured to use SSO.");
                return InvalidJson("SsoInvalidIdentifierError");
            }

            // Validate SsoConfig exists and is Enabled
            var ssoConfig = await _ssoConfigRepository.GetByIdentifierAsync(domainHint);
            if (ssoConfig is not { Enabled: true })
            {
                _logger.LogError("SsoConfig not enabled.");
                return InvalidJson("SsoInvalidIdentifierError");
            }

            // Validate Authentication Scheme exists and is loaded (cache)
            var scheme = await _schemeProvider.GetSchemeAsync(organization.Id.ToString());
            if (scheme is not IDynamicAuthenticationScheme dynamicScheme)
            {
                _logger.LogError("Invalid authentication scheme for organization.");
                return InvalidJson("SsoInvalidIdentifierError");
            }

            // Run scheme validation
            try
            {
                await dynamicScheme.Validate();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while validating SSO dynamic scheme.");
                return InvalidJson("SsoInvalidIdentifierError");
            }

            var tokenable = new SsoTokenable(organization, _globalSettings.Sso.SsoTokenLifetimeInSeconds);
            var token = _dataProtector.Protect(tokenable);

            return new SsoPreValidateResponseModel(token);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "An error occurred during SSO prevalidation.");
            return InvalidJson("SsoInvalidIdentifierError");
        }
    }

    [HttpGet]
    public async Task<IActionResult> LoginAsync(string returnUrl)
    {
        var context = await _interaction.GetAuthorizationContextAsync(returnUrl, HttpContext.RequestAborted);

        // FIXME: Update this file to be null safe and then delete the line below
#nullable disable
        if (!context.Parameters.AllKeys.Contains("domain_hint") ||
            string.IsNullOrWhiteSpace(context.Parameters["domain_hint"]))
        {
            throw new Exception(_i18nService.T("NoDomainHintProvided"));
        }

        var ssoToken = context.Parameters[SsoTokenable.TokenIdentifier];

        if (string.IsNullOrWhiteSpace(ssoToken))
        {
            return Unauthorized("A valid SSO token is required to continue with SSO login");
        }

        var domainHint = context.Parameters["domain_hint"];
        var organization = await _organizationRepository.GetByIdentifierAsync(domainHint);
#nullable restore

        if (organization == null)
        {
            return InvalidJson("OrganizationNotFoundByIdentifierError");
        }

        var tokenable = _dataProtector.Unprotect(ssoToken);

        if (!tokenable.TokenIsValid(organization))
        {
            return Unauthorized("The SSO token associated with your request is expired. A valid SSO token is required to continue.");
        }

        return RedirectToAction(nameof(ExternalChallenge), new
        {
            scheme = organization.Id.ToString(),
            returnUrl,
            state = context.Parameters["state"],
            userIdentifier = context.Parameters["session_state"],
            ssoToken
        });
    }

    [HttpGet]
    public IActionResult ExternalChallenge(string scheme, string returnUrl, string state, string userIdentifier, string ssoToken)
    {
        ValidateSchemeAgainstSsoToken(scheme, ssoToken);

        if (string.IsNullOrEmpty(returnUrl))
        {
            returnUrl = "~/";
        }

        // Clean the returnUrl
        returnUrl = CoreHelpers.ReplaceWhiteSpace(returnUrl, string.Empty);
        if (!Url.IsLocalUrl(returnUrl) && !_interaction.IsValidReturnUrl(returnUrl))
        {
            throw new Exception(_i18nService.T("InvalidReturnUrl"));
        }

        var props = new AuthenticationProperties
        {
            RedirectUri = Url.Action(nameof(ExternalCallback)),
            Items =
            {
                // scheme will get serialized into `State` and returned back
                { "scheme", scheme },
                { "return_url", returnUrl },
                { "state", state },
                { "user_identifier", userIdentifier },
            }
        };

        return Challenge(props, scheme);
    }

    /// <summary>
    /// Validates the scheme (organization ID) against the organization ID found in the ssoToken.
    /// </summary>
    /// <param name="scheme">The authentication scheme (organization ID) to validate.</param>
    /// <param name="ssoToken">The SSO token to validate against.</param>
    /// <exception cref="Exception">Thrown if the scheme (organization ID) does not match the organization ID found in the ssoToken.</exception>
    private void ValidateSchemeAgainstSsoToken(string scheme, string ssoToken)
    {
        SsoTokenable tokenable;

        try
        {
            tokenable = _dataProtector.Unprotect(ssoToken);
        }
        catch
        {
            throw new Exception(_i18nService.T("InvalidSsoToken"));
        }

        if (!Guid.TryParse(scheme, out var schemeOrgId) || tokenable.OrganizationId != schemeOrgId)
        {
            throw new Exception(_i18nService.T("SsoOrganizationIdMismatch"));
        }
    }

    [HttpGet]
    public async Task<IActionResult> ExternalCallback()
    {
        // Read external identity from the temporary cookie
        var result = await HttpContext.AuthenticateAsync(
            AuthenticationSchemes.SsoExternalCookie);

        if (!result.Succeeded)
        {
            throw new Exception(_i18nService.T("ExternalAuthenticationError"));
        }

        var (organizationId, ssoConfigData) = await GetEnabledSsoConfigAsync(result.Properties);
        EnsureExpectedAcrReturned(result.Principal, ssoConfigData);
        var subjectFallback = EntraSubjectFallback.From(ssoConfigData);
        var (idClaim, claims) = GetProviderUserId(result.Principal, ssoConfigData, subjectFallback);
        var providerUserId = idClaim.Value;
        var legacySubject = subjectFallback != null && EntraSubjectFallback.IsObjectId(idClaim.Type)
            ? result.Properties.GetString(subjectFallback.SubjectKey(organizationId.ToString(), providerUserId))
                ?? throw new InvalidOperationException(_i18nService.T("ExternalAuthenticationError"))
            : null;

        // See if the user has logged in with this SSO provider before and has already been provisioned.
        // This is signified by the user existing in the User table and the SSOUser table for the SSO provider they're using.
        var possibleSsoLinkedUser = await _userRepository.GetBySsoUserAsync(providerUserId, organizationId);

        // We will look these up as required (lazy resolution) to avoid multiple DB hits.
        Organization? organization = null;
        OrganizationUser? orgUser = null;

        if (possibleSsoLinkedUser == null && legacySubject != null && legacySubject != providerUserId)
        {
            possibleSsoLinkedUser = await _userRepository.GetBySsoUserAsync(legacySubject, organizationId);
            if (possibleSsoLinkedUser != null)
            {
                var userId = possibleSsoLinkedUser.Id;
                // Some database collations ignore case, but an OIDC subject is case-sensitive.
                var link = await _ssoUserRepository.GetByUserIdOrganizationIdAsync(organizationId, userId);
                if (link?.ExternalId != legacySubject)
                {
                    throw new InvalidOperationException(_i18nService.T("SsoLinkConflict"));
                }

                orgUser = await _organizationUserRepository.GetByOrganizationAsync(organizationId, userId)
                    ?? throw new InvalidOperationException(_i18nService.T("CouldNotFindOrganizationUser", userId, organizationId));
                organization = await GetOrganizationByIdAsync(organizationId);
                EnforceAllowedOrgUserStatus(orgUser.Status,
                    [OrganizationUserStatusType.Accepted, OrganizationUserStatusType.Confirmed], organization.DisplayName());
                await CreateSsoUserRecordAsync(providerUserId, userId, organizationId, orgUser);
            }
        }

        // The user has not authenticated with this SSO provider before.
        // They could have an existing Bitwarden account in the User table though.
        if (possibleSsoLinkedUser == null)
        {
            // FIXME: Update this file to be null safe and then delete the line below
#nullable disable
            // If we're manually linking to SSO, the user's external identifier will be passed as query string parameter.
            var userIdentifier = result.Properties.Items.Keys.Contains("user_identifier")
                ? result.Properties.Items["user_identifier"]
                : null;

            try
            {
                var (resolvedUser, foundOrganization, foundOrCreatedOrgUser) =
                    await CreateUserAndOrgUserConditionallyAsync(
                        organizationId,
                        providerUserId,
                        claims,
                        userIdentifier,
                        ssoConfigData);

                possibleSsoLinkedUser = resolvedUser;
                organization = foundOrganization;
                orgUser = foundOrCreatedOrgUser;
            }
            catch (SsoAuthnRequiresInviteAcceptanceException ex)
            {
                // Clean up external auth cookie so retry attempts start fresh.
                // Mirrors the success path's cleanup at the end of ExternalCallback.
                await HttpContext.SignOutAsync(
                    AuthenticationSchemes.SsoExternalCookie);

                var redirectUrl = SsoRedirectUrlBuilder.BuildLoginRedirectUrl(
                    _globalSettings.BaseServiceUri.VaultWithHash,
                    ex.UserEmail,
                    ex.OrganizationId,
                    ex.OrganizationDisplayName,
                    SsoRedirectUrlBuilder.ErrorCodes.InviteAcceptanceRequired);

                return Redirect(redirectUrl);
            }
            catch (SsoAuthnRequiresOrgMembershipException ex)
            {
                // Same cleanup + redirect contract as the invite-acceptance catch above,
                // but emits the OrgMembershipRequired errorCode so the client can dispatch
                // its own match/no-match split (see SsoAuthnRequiresOrgMembershipException
                // for the two scenarios that converge here).
                await HttpContext.SignOutAsync(
                    AuthenticationSchemes.SsoExternalCookie);

                var redirectUrl = SsoRedirectUrlBuilder.BuildLoginRedirectUrl(
                    _globalSettings.BaseServiceUri.VaultWithHash,
                    ex.UserEmail,
                    ex.OrganizationId,
                    ex.OrganizationDisplayName,
                    SsoRedirectUrlBuilder.ErrorCodes.OrgMembershipRequired);

                return Redirect(redirectUrl);
            }
            catch (SsoAuthnStagedOrgUserRequiresInviteAcceptanceException ex)
            {
                // Sign out the external auth cookie and redirect to /login with
                // StagedOrgUserInviteAcceptanceRequired so the client can prompt the user to
                // check their email for the invite that was just sent by the Staged-user promotion.
                await HttpContext.SignOutAsync(
                    AuthenticationSchemes.SsoExternalCookie);

                var redirectUrl = SsoRedirectUrlBuilder.BuildLoginRedirectUrl(
                    _globalSettings.BaseServiceUri.VaultWithHash,
                    ex.UserEmail,
                    ex.OrganizationId,
                    ex.OrganizationDisplayName,
                    SsoRedirectUrlBuilder.ErrorCodes.StagedOrgUserInviteAcceptanceRequired);

                return Redirect(redirectUrl);
            }
            catch (SsoAuthnNoSeatsAvailableException)
            {
                // Sign out the external auth cookie and redirect directly to the client's
                // terminal error page.
                await HttpContext.SignOutAsync(
                    AuthenticationSchemes.SsoExternalCookie);

                var redirectUrl = SsoRedirectUrlBuilder.BuildSsoLoginFailedRedirectUrl(
                    _globalSettings.BaseServiceUri.VaultWithHash,
                    SsoRedirectUrlBuilder.SsoLoginFailedErrorKind.NoSeatsAvailable);

                return Redirect(redirectUrl);
            }
#nullable restore
        }

        User resolvedSsoLinkedUser = possibleSsoLinkedUser
                                              ?? throw new Exception(_i18nService.T("UserShouldBeFound"));

        await PreventOrgUserLoginIfStatusInvalidAsync(organization, organizationId, orgUser, resolvedSsoLinkedUser);

        // This allows us to collect any additional claims or properties
        // for the specific protocols used and store them in the local auth cookie.
        // this is typically used to store data needed for signout from those protocols.
        var additionalLocalClaims = new List<Claim>();
        var localSignInProps = new AuthenticationProperties
        {
            IsPersistent = true,
            ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(1)
        };
        ProcessLoginCallback(result, additionalLocalClaims, localSignInProps);

        // Issue authentication cookie for user
        await HttpContext.SignInAsync(
            new IdentityServerUser(resolvedSsoLinkedUser.Id.ToString())
            {
                DisplayName = resolvedSsoLinkedUser.Email,
                IdentityProvider = organizationId.ToString(),
                AdditionalClaims = additionalLocalClaims.ToArray()
            }, localSignInProps);

        // Delete temporary cookie used during external authentication
        await HttpContext.SignOutAsync(AuthenticationSchemes.SsoExternalCookie);

        // FIXME: Update this file to be null safe and then delete the line below
#nullable disable
        // Retrieve return URL
        var returnUrl = result.Properties.Items["return_url"] ?? "~/";
#nullable restore

        // Check if external login is in the context of an OIDC request
        var context = await _interaction.GetAuthorizationContextAsync(returnUrl, HttpContext.RequestAborted);
        if (context != null)
        {
            if (IsNativeClient(context))
            {
                // The client is native, so this change in how to
                // return the response is for better UX for the end user.
                HttpContext.Response.StatusCode = 200;
                HttpContext.Response.Headers["Location"] = string.Empty;
                return View("Redirect", new RedirectViewModel { RedirectUrl = returnUrl });
            }
        }

        return Redirect(returnUrl);
    }

    // FIXME: Update this file to be null safe and then delete the line below
#nullable disable
    [HttpGet]
    public async Task<IActionResult> LogoutAsync(string logoutId)
    {
        // Build a model so the logged out page knows what to display
        var (updatedLogoutId, redirectUri, externalAuthenticationScheme) = await GetLoggedOutDataAsync(logoutId);

        if (User?.Identity.IsAuthenticated == true)
        {
            // Delete local authentication cookie
            await HttpContext.SignOutAsync();
        }

        // HACK: Temporary workaround for the time being that doesn't try to sign out of OneLogin schemes,
        // which doesn't support SLO
        if (externalAuthenticationScheme != null && !externalAuthenticationScheme.Contains("onelogin"))
        {
            // Build a return URL so the upstream provider will redirect back
            // to us after the user has logged out. this allows us to then
            // complete our single sign-out processing.
            var url = Url.Action("Logout", new { logoutId = updatedLogoutId });

            // This triggers a redirect to the external provider for sign-out
            return SignOut(new AuthenticationProperties { RedirectUri = url }, externalAuthenticationScheme);
        }

        if (redirectUri != null)
        {
            return View("Redirect", new RedirectViewModel { RedirectUrl = redirectUri });
        }
        else
        {
            return Redirect("~/");
        }
    }
#nullable restore

    /// <summary>
    /// Gets the enabled SSO configuration of the organization that the external login was challenged for.
    /// Each organization's SSO scheme is named for its organization id.
    /// </summary>
    /// <exception cref="Exception">Thrown if the scheme is not an organization id, or if the organization
    /// has no enabled SSO configuration.</exception>
    private async Task<(Guid organizationId, SsoConfigurationData ssoConfigData)> GetEnabledSsoConfigAsync(
        AuthenticationProperties properties)
    {
        if (!properties.Items.TryGetValue("scheme", out var scheme) ||
            !Guid.TryParse(scheme, out var organizationId))
        {
            throw new Exception(_i18nService.T("SSOProviderIsNotAnOrgId", scheme));
        }

        var ssoConfig = await _ssoConfigRepository.GetByOrganizationIdAsync(organizationId);
        if (ssoConfig == null || !ssoConfig.Enabled)
        {
            throw new Exception(_i18nService.T("OrganizationOrSsoConfigNotFound"));
        }

        return (organizationId, ssoConfig.GetData());
    }

    /// <summary>
    /// Ensures the external login returned the authentication context class reference (acr) that the
    /// SSO configuration expects, when it expects one.
    /// </summary>
    /// <exception cref="Exception">Thrown if the expected acr is missing or different.</exception>
    private void EnsureExpectedAcrReturned(ClaimsPrincipal externalUser, SsoConfigurationData ssoConfigData)
    {
        if (string.IsNullOrWhiteSpace(ssoConfigData.ExpectedReturnAcrValue))
        {
            return;
        }

        var acrClaim = externalUser.FindFirst(JwtClaimTypes.AuthenticationContextClassReference);
        if (acrClaim?.Value != ssoConfigData.ExpectedReturnAcrValue)
        {
            throw new Exception(_i18nService.T("AcrMissingOrInvalid"));
        }
    }

    /// <summary>
    /// Gets the external user's id, as issued by the identity provider, and the external user's other claims.
    /// The id claim is left out of the other claims so it is not reused when provisioning the user.
    /// </summary>
    /// <exception cref="Exception">Thrown if no claim holds a usable user id.</exception>
    private (Claim idClaim, IEnumerable<Claim> otherClaims) GetProviderUserId(
        ClaimsPrincipal externalUser, SsoConfigurationData ssoConfigData, EntraSubjectFallback? subjectFallback)
    {
        // FIXME: Update this file to be null safe and then delete the line below
#nullable disable
        // Ensure the NameIdentifier used is not a transient name ID, if so, we need a different attribute
        //  for the user identifier.
        static bool nameIdIsNotTransient(Claim c) => c.Type == ClaimTypes.NameIdentifier
                                                     && (c.Properties == null
                                                         || !c.Properties.TryGetValue(Saml2PropertyKeys.ClaimFormat,
                                                             out var claimFormat)
                                                         || claimFormat != Saml2NameIdFormats.Transient);

        // Try to determine the unique id of the external user (issued by the provider)
        // the most common claim type for that are the sub claim and the NameIdentifier
        // depending on the external provider, some other claim type might be used
        var customUserIdClaimTypes = ssoConfigData.GetAdditionalUserIdClaimTypes();
        var configuredClaim = externalUser.FindFirst(c => customUserIdClaimTypes.Contains(c.Type));
        if (configuredClaim == null && subjectFallback != null)
        {
            // OIDC inbound mapping may expose the other spelling of the configured oid claim.
            configuredClaim = externalUser.FindFirst(c => EntraSubjectFallback.IsObjectId(c.Type));
            if (configuredClaim == null && customUserIdClaimTypes.All(EntraSubjectFallback.IsObjectId))
            {
                throw new InvalidOperationException(_i18nService.T("UnknownUserId"));
            }
        }
        var userIdClaim = configuredClaim ??
                          externalUser.FindFirst(JwtClaimTypes.Subject) ??
                          externalUser.FindFirst(nameIdIsNotTransient) ??
                          // Some SAML providers may use the `uid` attribute for this
                          //    where a transient NameID has been sent in the subject
                          externalUser.FindFirst("uid") ??
                          externalUser.FindFirst("upn") ??
                          externalUser.FindFirst("eppn") ??
                          throw new Exception(_i18nService.T("UnknownUserId"));
#nullable restore

        var otherClaims = externalUser.Claims.ToList();
        otherClaims.Remove(userIdClaim);

        return (userIdClaim, otherClaims);
    }

    /// <summary>
    /// This function seeks to set up the org user record or create a new user record based on the conditions
    /// below.
    ///
    /// This handles three different scenarios:
    /// 1. Creating an SsoUser link for an existing User and OrganizationUser
    ///     - User is a member of the organization, but hasn't authenticated with the org's SSO provider before.
    /// 2. Creating a new User and a new OrganizationUser, then establishing an SsoUser link
    ///     - User is joining the organization through JIT provisioning, without a pending invitation
    /// 3. Creating a new User for an existing OrganizationUser (created by invitation), then establishing an SsoUser link
    ///     - User is signing in with a pending invitation.
    /// </summary>
    /// <param name="organizationId">The organization whose SSO configuration the user signed in through.</param>
    /// <param name="providerUserId">The external identity provider's user identifier.</param>
    /// <param name="claims">The claims from the external IdP.</param>
    /// <param name="userIdentifier">The user identifier used for manual SSO linking.</param>
    /// <param name="ssoConfigData">The SSO configuration for the organization.</param>
    /// <returns>Guaranteed to return the user to sign in as well as the found organization and org user.</returns>
    /// <exception cref="Exception">An exception if the user cannot be provisioned as requested.</exception>
    private async Task<(User resolvedUser, Organization foundOrganization, OrganizationUser foundOrgUser)> CreateUserAndOrgUserConditionallyAsync(
            Guid organizationId,
            string providerUserId,
            IEnumerable<Claim> claims,
            string userIdentifier,
            SsoConfigurationData ssoConfigData
        )
    {
        // Try to get the email from the claims as we don't know if we have a user record yet.
        var name = GetName(claims, ssoConfigData.GetAdditionalNameClaimTypes());
        var email = TryGetEmailAddress(claims, ssoConfigData, providerUserId);

        User? possibleExistingUser;
        if (string.IsNullOrWhiteSpace(userIdentifier))
        {
            if (string.IsNullOrWhiteSpace(email))
            {
                throw new Exception(_i18nService.T("CannotFindEmailClaim"));
            }

            possibleExistingUser = await _userRepository.GetByEmailAsync(email);
        }
        else
        {
            possibleExistingUser = await GetUserFromManualLinkingDataAsync(userIdentifier);
        }

        // Find the org (we error if we can't find an org because no org is not valid)
        var organization = await GetOrganizationByIdAsync(organizationId);

        // Try to find an org user (null org user possible and valid here)
        var possibleOrgUser = await GetOrganizationUserByUserAndOrgIdOrEmailAsync(possibleExistingUser, organization.Id, email);

        //----------------------------------------------------
        // Scenario 1: We've found the user in the User table
        //----------------------------------------------------
        if (possibleExistingUser != null)
        {
            User guaranteedExistingUser = possibleExistingUser;

            if (guaranteedExistingUser.UsesKeyConnector &&
                (possibleOrgUser == null
                 || possibleOrgUser.Status == OrganizationUserStatusType.Invited
                 || possibleOrgUser.Status == OrganizationUserStatusType.Staged))
            {
                throw new Exception(_i18nService.T("UserAlreadyExistsKeyConnector"));
            }

            OrganizationUser guaranteedOrgUser = possibleOrgUser ?? throw new SsoAuthnRequiresOrgMembershipException(
                organization.Id,
                organization.DisplayName(),
                guaranteedExistingUser.Email);

            /*
             * ----------------------------------------------------
             *              Critical Code Checks Here
             *
             * We want to ensure a user is not in the invited or staged state
             * explicitly. Users in the invited state cannot complete
             * SSO authentication. Instead of failing with a server
             * error page, we throw a typed exception so the SSO
             * callback can redirect the user back to the web client's
             * /login with a error prompting them to sign in with their
             * master password and accept the invite first.
             *
             * The security-critical property is unchanged: no SsoUser
             * row is written and no auth session is established for
             * invited users.
             *
             * See internal doc called "Added Context for SSO Login
             * Flows" for further details.
             * ----------------------------------------------------
             */
            if (guaranteedOrgUser.Status == OrganizationUserStatusType.Invited)
            {
                // Org User is invited – must accept via email first.
                // Use the existing User's email (non-nullable, canonical) rather than the
                // OrganizationUser's invite-target email (nullable) — they refer to the
                // same person in this scenario, and the existing user's email is what
                // the redirected login form will pre-fill.
                throw new SsoAuthnRequiresInviteAcceptanceException(
                    organization.Id,
                    organization.DisplayName(),
                    guaranteedExistingUser.Email);
            }

            if (guaranteedOrgUser.Status == OrganizationUserStatusType.Staged)
            {
                await PromoteStagedOrgUserAndSendInviteAsync(guaranteedOrgUser, organization);

                throw new SsoAuthnStagedOrgUserRequiresInviteAcceptanceException(
                    organization.Id,
                    organization.DisplayName(),
                    guaranteedExistingUser.Email);
            }

            // If the user already exists in Bitwarden, we require that the user already be in the org,
            // and that they are either Accepted or Confirmed.
            EnforceAllowedOrgUserStatus(
                guaranteedOrgUser.Status,
                allowedStatuses: [
                    OrganizationUserStatusType.Accepted,
                    OrganizationUserStatusType.Confirmed
                ],
                organization.DisplayName());

            // Since we're in the auto-provisioning logic, this means that the user exists, but they have not
            // authenticated with the org's SSO provider before now (otherwise we wouldn't be auto-provisioning them).
            // We've verified that the user is Accepted or Confirmed, so we can create an SsoUser link and proceed
            // with authentication.
            await CreateSsoUserRecordAsync(providerUserId, guaranteedExistingUser.Id, organization.Id, guaranteedOrgUser);

            return (guaranteedExistingUser, organization, guaranteedOrgUser);
        }

        // Run before user creation so a NoSeatsAvailable throw doesn't persist a
        // new BW User row + fire its welcome email for an SSO login that
        // won't complete. Staged rows aren't seat-counted; a Staged→Invited promotion
        // consumes a seat and must gate here alongside the fresh-JIT case.
        var willPromoteStagedOrgUser = possibleOrgUser?.Status == OrganizationUserStatusType.Staged;
        PrivilegedControlsSeatReservationResult? privilegedControlsSeatReservation = null;

        if (possibleOrgUser == null || willPromoteStagedOrgUser)
        {
            await EnsureSeatAvailableAsync(organization);

            if (possibleOrgUser is { Status: OrganizationUserStatusType.Staged, AccessPam: true })
            {
                privilegedControlsSeatReservation = await _reservePrivilegedControlsSeatsCommand.RunAsync(organization, 1);
                if (!privilegedControlsSeatReservation.Success)
                {
                    possibleOrgUser.AccessPam = false;
                }
            }
        }

        // If the email domain is verified, we can mark the email as verified
        if (string.IsNullOrWhiteSpace(email))
        {
            throw new Exception(_i18nService.T("CannotFindEmailClaim"));
        }

        var emailVerified = false;
        var emailDomain = CoreHelpers.GetEmailDomain(email);
        if (!string.IsNullOrWhiteSpace(emailDomain))
        {
            var organizationDomain =
                await _organizationDomainRepository.GetDomainByOrgIdAndDomainNameAsync(organization.Id, emailDomain);
            emailVerified = organizationDomain?.VerifiedDate.HasValue ?? false;
        }

        //--------------------------------------------------
        // Scenarios 2 and 3: We need to register a new user
        //--------------------------------------------------
        var newUser = new User
        {
            Name = name,
            Email = email,
            EmailVerified = emailVerified,
            ApiKey = CoreHelpers.SecureRandomString(30)
        };

        // Always use RegisterSSOAutoProvisionedUserAsync to ensure organization context is available
        // for domain validation (BlockClaimedDomainAccountCreation policy) and welcome emails.
        // The feature flag logic for welcome email templates is handled internally by RegisterUserCommand.
        await _registerUserCommand.RegisterSSOAutoProvisionedUserAsync(newUser, organization);

        // If the organization has 2fa policy enabled, make sure to default jit user 2fa to email
        var twoFactorPolicy = await _policyQuery.RunAsync(organization.Id, PolicyType.TwoFactorAuthentication);
        if (twoFactorPolicy.Enabled)
        {
            newUser.SetTwoFactorProviders(new Dictionary<TwoFactorProviderType, TwoFactorProvider>
            {
                [TwoFactorProviderType.Email] = new TwoFactorProvider
                {
                    MetaData = new Dictionary<string, object> { ["Email"] = newUser.Email.ToLowerInvariant() },
                    Enabled = true
                }
            });
            await _userService.UpdateTwoFactorProviderAsync(newUser, TwoFactorProviderType.Email);
        }

        //-----------------------------------------------------------------
        // Scenario 2: We also need to create an OrganizationUser
        // This means that an invitation was not sent for this user and we
        // need to establish their invited status now.
        //-----------------------------------------------------------------
        if (possibleOrgUser == null)
        {
            if (_featureService.IsEnabled(FeatureFlagKeys.SsoJitProvisionValidOrgUser))
            {
                possibleOrgUser = await _jitProvisionOrganizationUserCommand.RunAsync(organization.Id, email);
            }
            else
            {
                possibleOrgUser = new OrganizationUser
                {
                    OrganizationId = organization.Id,
                    UserId = newUser.Id,
                    Type = OrganizationUserType.User,
                    Status = OrganizationUserStatusType.Invited
                };
                await _organizationUserRepository.CreateAsync(possibleOrgUser);
            }
        }

        //-----------------------------------------------------------------
        // Scenario 3: There is already an existing OrganizationUser
        // That was established through an invitation OR was staged by admin. Staged rows are
        // promoted to Invited, and the row is left without a UserId (the flag-off path still sets it).
        //-----------------------------------------------------------------
        else
        {
            var ssoJitProvisionValidOrgUserEnabled = _featureService.IsEnabled(FeatureFlagKeys.SsoJitProvisionValidOrgUser);

            if (possibleOrgUser.Status == OrganizationUserStatusType.Staged)
            {
                // The Password Manager member seat was checked up front, before user creation, so it is safe to
                // consume it here. If the Privileged Controls seat reservation failed, AccessPam was set to false on
                // possibleOrgUser in memory, and the ReplaceAsync below saves that change.
                if (ssoJitProvisionValidOrgUserEnabled)
                {
                    possibleOrgUser.Invite();
                }
                else
                {
                    possibleOrgUser.Status = OrganizationUserStatusType.Invited;
                }
            }

            if (!ssoJitProvisionValidOrgUserEnabled)
            {
                possibleOrgUser.UserId = newUser.Id;
            }
            possibleOrgUser.RevisionDate = DateTime.UtcNow;
            await _organizationUserRepository.ReplaceAsync(possibleOrgUser);

            if (privilegedControlsSeatReservation?.Error is PrivilegedControlsSeatLimitReachedError)
            {
                await _sendPrivilegedControlsSeatNeededEmailCommand.RunAsync(
                    organization, possibleOrgUser.Email ?? newUser.Email);
            }
        }

        // Create the SsoUser record to link the user to the SSO provider.
        await CreateSsoUserRecordAsync(providerUserId, newUser.Id, organization.Id, possibleOrgUser);

        return (newUser, organization, possibleOrgUser);
    }

    /// <summary>
    /// Verifies the org has room to consume one additional seat and, on cloud with
    /// autoscale enabled, attempts to grow the seat cap by one. Throws
    /// <see cref="SsoAuthnNoSeatsAvailableException"/> when neither is possible.
    /// No-op when <see cref="Organization.Seats"/> is null (unlimited). Call before
    /// any transition that will move a row into a status counted by the occupied-seat
    /// query (Invited / Accepted / Confirmed).
    /// </summary>
    private async Task EnsureSeatAvailableAsync(Organization organization)
    {
        if (!organization.Seats.HasValue)
        {
            return;
        }

        var occupiedSeats =
            await _organizationRepository.GetOccupiedSeatCountByOrganizationIdAsync(organization.Id);
        var initialSeatCount = organization.Seats.Value;
        var availableSeats = initialSeatCount - occupiedSeats.Total;
        if (availableSeats >= 1)
        {
            return;
        }

        if (_globalSettings.SelfHosted)
        {
            _logger.LogInformation(
                "SSO auto provisioning failed: self-hosted instance at seat cap for organization {OrganizationId}.",
                organization.Id);
            throw new SsoAuthnNoSeatsAvailableException();
        }

        try
        {
            await _organizationService.AutoAddSeatsAsync(organization, 1);
        }
        catch (Exception e)
        {
            if (organization.Seats.Value != initialSeatCount)
            {
                await _organizationService.AdjustSeatsAsync(organization.Id,
                    initialSeatCount - organization.Seats.Value);
            }

            _logger.LogInformation(e, "SSO auto provisioning failed");
            throw new SsoAuthnNoSeatsAvailableException();
        }
    }

    /// <summary>
    /// Promotes a Staged <see cref="OrganizationUser"/> row to
    /// <see cref="OrganizationUserStatusType.Invited"/> and sends the org invite email.
    /// Mutates only <see cref="OrganizationUser.Status"/> and
    /// <see cref="OrganizationUser.RevisionDate"/>; <see cref="OrganizationUser.UserId"/>
    /// is left null.
    /// </summary>
    private async Task PromoteStagedOrgUserAndSendInviteAsync(
        OrganizationUser orgUser,
        Organization organization)
    {
        await EnsureSeatAvailableAsync(organization);

        var ssoJitProvisionValidOrgUserEnabled = _featureService.IsEnabled(FeatureFlagKeys.SsoJitProvisionValidOrgUser);
        var previousStatus = orgUser.Status;
        var previousRevisionDate = orgUser.RevisionDate;
        var previousAccessPam = orgUser.AccessPam;

        PrivilegedControlsSeatReservationResult? privilegedControlsSeatReservation = null;
        if (orgUser.AccessPam)
        {
            privilegedControlsSeatReservation = await _reservePrivilegedControlsSeatsCommand.RunAsync(organization, 1);
            if (!privilegedControlsSeatReservation.Success)
            {
                orgUser.AccessPam = false;
            }
        }

        if (ssoJitProvisionValidOrgUserEnabled)
        {
            orgUser.Invite();
        }
        else
        {
            orgUser.Status = OrganizationUserStatusType.Invited;
            orgUser.RevisionDate = DateTime.UtcNow;
        }
        await _organizationUserRepository.ReplaceAsync(orgUser);

        try
        {
            await _sendOrganizationInvitesCommand.SendInvitesAsync(new SendInvitesRequest(
                users: [orgUser],
                organization: organization,
                initOrganization: false,
                invitingUserId: null));
        }
        catch (Exception e)
        {
            // Revert the promotion so the seat isn't consumed and the next SSO attempt
            // re-runs the full promote-and-invite instead of dead-ending on the
            // "accept your invite" redirect for an invite that was never delivered.
            _logger.LogError(e, "Failed to send org invite for SSO Staged org user promotion");

            if (ssoJitProvisionValidOrgUserEnabled)
            {
                orgUser.RevertInvite();
            }
            else
            {
                orgUser.Status = previousStatus;
            }
            orgUser.RevisionDate = previousRevisionDate;
            orgUser.AccessPam = previousAccessPam;
            await _organizationUserRepository.ReplaceAsync(orgUser);

            throw;
        }

        if (privilegedControlsSeatReservation?.Error is PrivilegedControlsSeatLimitReachedError)
        {
            await _sendPrivilegedControlsSeatNeededEmailCommand.RunAsync(organization, orgUser.Email!);
        }
    }

    /// <summary>
    /// Validates an organization user is allowed to log in via SSO and blocks invalid statuses.
    /// Lazily resolves the organization and organization user if not provided.
    /// </summary>
    /// <param name="organization">The target organization; if null, resolved from <paramref name="organizationId"/>.</param>
    /// <param name="organizationId">The organization whose SSO configuration the user signed in through.</param>
    /// <param name="orgUser">The organization-user record; if null, looked up by user/org or user email for invited users.</param>
    /// <param name="user">The user attempting to sign in (existing or newly provisioned).</param>
    /// <exception cref="Exception">Thrown if the organization cannot be found;
    /// the organization user cannot be found; or the organization user status is not allowed.</exception>
    private async Task PreventOrgUserLoginIfStatusInvalidAsync(
        Organization? organization,
        Guid organizationId,
        OrganizationUser? orgUser,
        User user)
    {
        // Lazily get organization if not already known
        organization ??= await GetOrganizationByIdAsync(organizationId);

        // Lazily get the org user if not already known
        orgUser ??= await GetOrganizationUserByUserAndOrgIdOrEmailAsync(
            user,
            organization.Id,
            user.Email);

        if (orgUser != null)
        {
            // Invited is allowed at this point because we know the user is trying to accept an org invite.
            // Staged users are handled earlier and converted to invited. 
            EnforceAllowedOrgUserStatus(
                orgUser.Status,
                allowedStatuses: [
                    OrganizationUserStatusType.Invited,
                    OrganizationUserStatusType.Accepted,
                    OrganizationUserStatusType.Confirmed,
                ],
                organization.DisplayName());
        }
        else
        {
            throw new Exception(_i18nService.T("CouldNotFindOrganizationUser", user.Id, organization.Id));
        }
    }

    private async Task<User?> GetUserFromManualLinkingDataAsync(string userIdentifier)
    {
        User? user = null;
        var split = userIdentifier.Split(",");
        if (split.Length < 2)
        {
            throw new Exception(_i18nService.T("InvalidUserIdentifier"));
        }

        var userId = split[0];
        var token = split[1];

        var tokenOptions = new TokenOptions();

        var claimedUser = await _userService.GetUserByIdAsync(userId);
        if (claimedUser != null)
        {
            var tokenIsValid = await _userManager.VerifyUserTokenAsync(
                claimedUser, tokenOptions.PasswordResetTokenProvider, TokenPurposes.LinkSso, token);
            if (tokenIsValid)
            {
                user = claimedUser;
            }
            else
            {
                throw new Exception(_i18nService.T("UserIdAndTokenMismatch"));
            }
        }

        return user;
    }

    /// <summary>
    /// Gets the organization by id.
    /// </summary>
    /// <exception cref="Exception">Errors if the organization cannot be found by the id.</exception>
    private async Task<Organization> GetOrganizationByIdAsync(Guid organizationId)
    {
        var organization = await _organizationRepository.GetByIdAsync(organizationId);

        if (organization == null)
        {
            throw new Exception(_i18nService.T("CouldNotFindOrganization", organizationId));
        }

        return organization;
    }

    /// <summary>
    /// Attempts to get an <see cref="OrganizationUser"/> for a given organization
    /// by first checking for an existing user relationship, and if none is found,
    /// by looking up the organization user via their email address for rows not
    /// yet linked to a User by Id.
    /// </summary>
    /// <param name="user">The existing user entity to be looked up in OrganizationUsers table.</param>
    /// <param name="organizationId">Organization id from the provider data.</param>
    /// <param name="email">Email used to look up an OrganizationUser row that isn't
    /// linked to a User by Id yet.</param>
    private async Task<OrganizationUser?> GetOrganizationUserByUserAndOrgIdOrEmailAsync(
        User? user,
        Guid organizationId,
        string? email)
    {
        OrganizationUser? orgUser = null;

        // Try to find OrgUser via existing User Id.
        // This covers any OrganizationUser state after they have accepted an invite.
        if (user != null)
        {
            var orgUsersByUserId = await _organizationUserRepository.GetManyByUserAsync(user.Id);
            orgUser = orgUsersByUserId.SingleOrDefault(u => u.OrganizationId == organizationId);
        }

        // If no Org User found by Existing User Id - search all the organization's users via email.
        // This covers users whose OrganizationUser row isn't yet linked to a User by Id
        if (email != null)
        {
            // NOTE: this can return users in any status - so we count on the caller to enforce that the status is valid for SSO login.
            orgUser ??= await _organizationUserRepository.GetByOrganizationEmailAsync(organizationId, email);
        }

        return orgUser;
    }

    private void EnforceAllowedOrgUserStatus(
        OrganizationUserStatusType statusToCheckAgainst,
        OrganizationUserStatusType[] allowedStatuses,
        string organizationDisplayNameForLogging)
    {
        // if this status is one of the allowed ones, just return
        if (allowedStatuses.Contains(statusToCheckAgainst))
        {
            return;
        }

        // otherwise throw the appropriate exception
        switch (statusToCheckAgainst)
        {
            case OrganizationUserStatusType.Revoked:
                // Revoked users may not be (auto)‑provisioned
                throw new Exception(
                    _i18nService.T("OrganizationUserAccessRevoked", organizationDisplayNameForLogging));
            default:
                // anything else is “unknown”
                throw new Exception(
                    _i18nService.T("OrganizationUserUnknownStatus", organizationDisplayNameForLogging));
        }
    }

    private IActionResult InvalidJson(string errorMessageKey, Exception? ex = null)
    {
        Response.StatusCode = ex == null ? 400 : 500;
        return Json(new ErrorResponseModel(_i18nService.T(errorMessageKey)));
    }

    /// <summary>
    /// Returns the value of the first claim whose type matches one of <paramref name="possibleNames"/>.
    /// See <see cref="ClaimsExtensions.GetFirstMatch"/> for the matching rules.
    /// </summary>
    private string? GetFirstMatchingClaimValue(IEnumerable<Claim> claims, params string[] possibleNames)
    {
        return _featureService.IsEnabled(FeatureFlagKeys.PM43656_EnableStrictClaimTypeMatching)
            ? claims.GetFirstMatch(possibleNames)
            : claims.GetFirstMatchByLettersOnly(possibleNames);
    }

    private string? TryGetEmailAddressFromClaims(IEnumerable<Claim> claims, IEnumerable<string> additionalClaimTypes)
    {
        var filteredClaims = claims.Where(c => !string.IsNullOrWhiteSpace(c.Value) && c.Value.Contains("@"));

        var email = GetFirstMatchingClaimValue(filteredClaims, additionalClaimTypes.ToArray()) ??
                    GetFirstMatchingClaimValue(filteredClaims, JwtClaimTypes.Email, ClaimTypes.Email,
                        Saml2ClaimTypes.Email, Saml2ClaimTypes.MaceMail, Saml2ClaimTypes.Pkcs9Email, "mail",
                        "emailaddress");
        if (!string.IsNullOrWhiteSpace(email))
        {
            return email;
        }

        var username = GetFirstMatchingClaimValue(filteredClaims, JwtClaimTypes.PreferredUserName,
            Saml2ClaimTypes.UserId, "uid");
        if (!string.IsNullOrWhiteSpace(username))
        {
            return username;
        }

        return null;
    }

    // FIXME: Update this file to be null safe and then delete the line below
#nullable disable
    private string GetName(IEnumerable<Claim> claims, IEnumerable<string> additionalClaimTypes)
    {
        var filteredClaims = claims.Where(c => !string.IsNullOrWhiteSpace(c.Value));

        var name = GetFirstMatchingClaimValue(filteredClaims, additionalClaimTypes.ToArray()) ??
                   GetFirstMatchingClaimValue(filteredClaims, JwtClaimTypes.Name, ClaimTypes.Name,
                       Saml2ClaimTypes.DisplayName, Saml2ClaimTypes.CommonName, "displayname", "cn");
        if (!string.IsNullOrWhiteSpace(name))
        {
            return name;
        }

        var givenName = GetFirstMatchingClaimValue(filteredClaims, Saml2ClaimTypes.GivenName, "givenname",
            "firstname", "fn", "fname", "nickname");
        var surname = GetFirstMatchingClaimValue(filteredClaims, Saml2ClaimTypes.Surname, "sn", "surname",
            "lastname");
        var nameParts = new[] { givenName, surname }.Where(p => !string.IsNullOrWhiteSpace(p));
        if (nameParts.Any())
        {
            return string.Join(' ', nameParts);
        }

        return null;
    }
#nullable restore

    private async Task CreateSsoUserRecordAsync(string providerUserId, Guid userId, Guid orgId,
        OrganizationUser orgUser)
    {
        // Delete existing SsoUser (if any) - avoids error if providerId has changed and the sso link is stale
        var existingSsoUser = await _ssoUserRepository.GetByUserIdOrganizationIdAsync(orgId, userId);
        if (existingSsoUser != null)
        {
            await _ssoUserRepository.DeleteAsync(userId, orgId);
            await _eventService.LogOrganizationUserEventAsync(orgUser, EventType.OrganizationUser_ResetSsoLink);
        }
        else
        {
            // If no stale user, this is the user's first Sso login ever
            await _eventService.LogOrganizationUserEventAsync(orgUser, EventType.OrganizationUser_FirstSsoLogin);
        }

        var ssoUser = new SsoUser { ExternalId = providerUserId, UserId = userId, OrganizationId = orgId, };
        await _ssoUserRepository.CreateAsync(ssoUser);
    }

    // FIXME: Update this file to be null safe and then delete the line below
#nullable disable
    private void ProcessLoginCallback(AuthenticateResult externalResult,
        List<Claim> localClaims, AuthenticationProperties localSignInProps)
    {
        // If the external system sent a session id claim, copy it over
        // so we can use it for single sign-out
        var sid = externalResult.Principal.Claims.FirstOrDefault(x => x.Type == JwtClaimTypes.SessionId);
        if (sid != null)
        {
            localClaims.Add(new Claim(JwtClaimTypes.SessionId, sid.Value));
        }

        // If the external provider issued an idToken, we'll keep it for signout
        var idToken = externalResult.Properties.GetTokenValue("id_token");
        if (idToken != null)
        {
            localSignInProps.StoreTokens(
                new[] { new AuthenticationToken { Name = "id_token", Value = idToken } });
        }
    }

    private async Task<(string, string, string)> GetLoggedOutDataAsync(string logoutId)
    {
        // Get context information (client name, post logout redirect URI and iframe for federated signout)
        var logout = await _interaction.GetLogoutContextAsync(logoutId, HttpContext.RequestAborted);
        string externalAuthenticationScheme = null;
        if (User?.Identity.IsAuthenticated == true)
        {
            var idp = User.FindFirst(JwtClaimTypes.IdentityProvider)?.Value;
            if (idp != null && idp != IdentityServerConstants.LocalIdentityProvider)
            {
                var provider = HttpContext.RequestServices.GetRequiredService<IAuthenticationHandlerProvider>();
                var handler = await provider.GetHandlerAsync(HttpContext, idp);

                if (handler is IAuthenticationSignOutHandler)
                {
                    if (logoutId == null)
                    {
                        // If there's no current logout context, we need to create one
                        // this captures necessary info from the current logged in user
                        // before we signout and redirect away to the external IdP for signout
                        logoutId = await _interaction.CreateLogoutContextAsync(HttpContext.RequestAborted);
                    }

                    externalAuthenticationScheme = idp;
                }
            }
        }

        return (logoutId, logout?.PostLogoutRedirectUri, externalAuthenticationScheme);
    }
#nullable restore

    /**
     * Tries to get a user's email from the claims and SSO configuration data or the provider user id if
     * the claims email extraction returns null.
     */
    private string? TryGetEmailAddress(
        IEnumerable<Claim> claims,
        SsoConfigurationData config,
        string providerUserId)
    {
        var email = TryGetEmailAddressFromClaims(claims, config.GetAdditionalEmailClaimTypes());

        // If email isn't populated from claims and providerUserId has @, assume it is the email.
        if (string.IsNullOrWhiteSpace(email) && providerUserId.Contains("@"))
        {
            email = providerUserId;
        }

        return email;
    }

    public bool IsNativeClient(DIM.AuthorizationRequest context)
    {
        return !context.RedirectUri.StartsWith("https", StringComparison.Ordinal)
               && !context.RedirectUri.StartsWith("http", StringComparison.Ordinal);
    }
}
