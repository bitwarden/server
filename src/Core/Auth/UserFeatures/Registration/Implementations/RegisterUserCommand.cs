using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.Models.Business.Tokenables;
using Bit.Core.AdminConsole.OrganizationFeatures.InviteLinks.Interfaces;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models;
using Bit.Core.Auth.Models.Api.Request.Accounts;
using Bit.Core.Auth.Models.Business.Tokenables;
using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Extensions;
using Bit.Core.Billing.Premium.Services;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.KeyManagement.Models.Data;
using Bit.Core.OrganizationFeatures.OrganizationSponsorships.FamiliesForEnterprise.Interfaces;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Core.Settings;
using Bit.Core.Tokens;
using Bit.Core.Utilities;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;

namespace Bit.Core.Auth.UserFeatures.Registration.Implementations;

public class RegisterUserCommand : IRegisterUserCommand
{
    private readonly ILogger<RegisterUserCommand> _logger;
    private readonly IGlobalSettings _globalSettings;
    private readonly IOrganizationUserRepository _organizationUserRepository;
    private readonly IOrganizationRepository _organizationRepository;
    private readonly IPolicyQuery _policyQuery;
    private readonly IOrganizationDomainRepository _organizationDomainRepository;
    private readonly IValidateOrganizationInviteLinkQuery _validateOrganizationInviteLinkQuery;
    private readonly Bitwarden.Server.Sdk.Features.IFeatureService _featureService;

    private readonly IDataProtectorTokenFactory<OrgUserInviteTokenable> _orgUserInviteTokenDataFactory;
    private readonly IDataProtectorTokenFactory<RegistrationEmailVerificationTokenable> _registrationEmailVerificationTokenDataFactory;
    private readonly IDataProtector _providerServiceDataProtector;

    private readonly IUserService _userService;
    private readonly IMailService _mailService;

    private readonly IValidateRedemptionTokenCommand _validateRedemptionTokenCommand;

    private readonly IDataProtectorTokenFactory<EmergencyAccessInviteTokenable> _emergencyAccessInviteTokenDataFactory;
    private readonly IDataProtectorTokenFactory<SalesAssistedRegistrationTokenable> _salesAssistedRegistrationTokenDataFactory;
    private readonly IReversePremiumTrialEnrollment _reversePremiumTrialEnrollment;
    private readonly ICreateUserCommand _createUserCommand;

    private readonly string _disabledUserRegistrationExceptionMsg = "Open registration has been disabled by the system administrator.";

    public RegisterUserCommand(
            ILogger<RegisterUserCommand> logger,
            IGlobalSettings globalSettings,
            IOrganizationUserRepository organizationUserRepository,
            IOrganizationRepository organizationRepository,
            IPolicyQuery policyQuery,
            IOrganizationDomainRepository organizationDomainRepository,
            IValidateOrganizationInviteLinkQuery validateOrganizationInviteLinkQuery,
            Bitwarden.Server.Sdk.Features.IFeatureService featureService,
            IDataProtectionProvider dataProtectionProvider,
            IDataProtectorTokenFactory<OrgUserInviteTokenable> orgUserInviteTokenDataFactory,
            IDataProtectorTokenFactory<RegistrationEmailVerificationTokenable> registrationEmailVerificationTokenDataFactory,
            IUserService userService,
            IMailService mailService,
            IValidateRedemptionTokenCommand validateRedemptionTokenCommand,
            IDataProtectorTokenFactory<EmergencyAccessInviteTokenable> emergencyAccessInviteTokenDataFactory,
            IDataProtectorTokenFactory<SalesAssistedRegistrationTokenable> salesAssistedRegistrationTokenDataFactory,
            IReversePremiumTrialEnrollment reversePremiumTrialEnrollment,
            ICreateUserCommand createUserCommand)
    {
        _logger = logger;
        _globalSettings = globalSettings;
        _organizationUserRepository = organizationUserRepository;
        _organizationRepository = organizationRepository;
        _policyQuery = policyQuery;
        _organizationDomainRepository = organizationDomainRepository;
        _validateOrganizationInviteLinkQuery = validateOrganizationInviteLinkQuery;
        _featureService = featureService;

        _orgUserInviteTokenDataFactory = orgUserInviteTokenDataFactory;
        _registrationEmailVerificationTokenDataFactory = registrationEmailVerificationTokenDataFactory;

        _userService = userService;
        _mailService = mailService;

        _validateRedemptionTokenCommand = validateRedemptionTokenCommand;
        _emergencyAccessInviteTokenDataFactory = emergencyAccessInviteTokenDataFactory;
        _salesAssistedRegistrationTokenDataFactory = salesAssistedRegistrationTokenDataFactory;
        _reversePremiumTrialEnrollment = reversePremiumTrialEnrollment;
        _createUserCommand = createUserCommand;

        _providerServiceDataProtector = dataProtectionProvider.CreateProtector("ProviderServiceDataProtector");
    }

    public async Task<IdentityResult> RegisterUser(User user)
    {
        await ValidateEmailDomainNotBlockedAsync(user.Email);

        var reversePremiumTrialAssignment = _reversePremiumTrialEnrollment.Assign(user, RegistrationPath.Other);

        var result = await _createUserCommand.CreateAsync(user);
        if (result == IdentityResult.Success)
        {
            _reversePremiumTrialEnrollment.RecordEnrollment(reversePremiumTrialAssignment);
            await _mailService.SendWelcomeEmailAsync(user);
        }

        return result;
    }

    public async Task<IdentityResult> RegisterSSOAutoProvisionedUserAsync(User user, Organization organization)
    {
        // Validate that the email domain is not blocked by another organization's policy
        await ValidateEmailDomainNotBlockedAsync(user.Email, organization.Id);

        var reversePremiumTrialAssignment = _reversePremiumTrialEnrollment.Assign(user, RegistrationPath.SsoProvisioned);

        var result = await _createUserCommand.CreateAsync(user);
        if (result == IdentityResult.Success)
        {
            _reversePremiumTrialEnrollment.RecordEnrollment(reversePremiumTrialAssignment);
            await SendWelcomeEmailAsync(user, organization);
        }

        return result;
    }

    public async Task<IdentityResult> RegisterUserViaOrganizationInviteToken(User user, RegisterFinishData registerFinishData,
        string orgInviteToken, Guid? orgUserId)
    {
        TryValidateOrgInviteToken(orgInviteToken, orgUserId, user);
        var orgUser = await SetUserEmail2FaIfOrgPolicyEnabledAsync(orgUserId, user);
        if (orgUserId.HasValue && orgUser?.Status != OrganizationUserStatusType.Invited)
        {
            throw new BadRequestException("Invalid organization user invitation.");
        }
        await ValidateEmailDomainNotBlockedAsync(user.Email, orgUser?.OrganizationId);

        user.ApiKey = CoreHelpers.SecureRandomString(30);

        if (!string.IsNullOrEmpty(orgInviteToken) && orgUserId.HasValue)
        {
            user.EmailVerified = true;
        }

        var reversePremiumTrialAssignment = _reversePremiumTrialEnrollment.Assign(user, RegistrationPath.OrganizationInvite);

        var result = await _createUserCommand.CreateAsync(user, registerFinishData);
        var organization = await GetOrganizationUserOrganization(orgUserId ?? Guid.Empty, orgUser);
        if (result == IdentityResult.Success)
        {
            _reversePremiumTrialEnrollment.RecordEnrollment(reversePremiumTrialAssignment);
            var sentWelcomeEmail = false;
            if (!string.IsNullOrEmpty(user.ReferenceData))
            {
                var referenceData = JsonConvert.DeserializeObject<Dictionary<string, object>>(user.ReferenceData) ?? [];
                if (referenceData.TryGetValue("initiationPath", out var value))
                {
                    var initiationPath = value.ToString() ?? string.Empty;
                    await SendAppropriateWelcomeEmailAsync(user, initiationPath, organization);
                    sentWelcomeEmail = true;
                    if (!string.IsNullOrEmpty(initiationPath))
                    {
                        return result;
                    }
                }
            }

            if (!sentWelcomeEmail)
            {
                await SendWelcomeEmailAsync(user, organization);
            }
        }

        return result;
    }

    /// <summary>
    /// This method attempts to validate the org invite token if provided. If the token is invalid an exception is thrown.
    /// If there is no exception it is assumed the token is valid or not provided and open registration is allowed.
    /// </summary>
    /// <param name="orgInviteToken">The organization invite token.</param>
    /// <param name="orgUserId">The organization user ID.</param>
    /// <param name="user">The user being registered.</param>
    /// <exception cref="BadRequestException">If validation fails then an exception is thrown.</exception>
    private void TryValidateOrgInviteToken(string orgInviteToken, Guid? orgUserId, User user)
    {
        var orgInviteTokenProvided = !string.IsNullOrWhiteSpace(orgInviteToken);

        if (orgInviteTokenProvided && orgUserId.HasValue)
        {
            // We have token data so validate it
            var tokenValidationError = OrgUserInviteTokenable.ValidateOrgUserInvite(
                _orgUserInviteTokenDataFactory, orgInviteToken, orgUserId.Value, user.Email);

            if (tokenValidationError == null)
            {
                return;
            }

            // Token data is invalid
            if (_globalSettings.DisableUserRegistration)
            {
                throw new BadRequestException(_disabledUserRegistrationExceptionMsg);
            }

            throw new BadRequestException(tokenValidationError.ErrorMessage);
        }

        // no token data or missing token data
        // Throw if open registration is disabled and there isn't an org invite token or an org user id
        // as you can't register without them.
        if (_globalSettings.DisableUserRegistration)
        {
            throw new BadRequestException(_disabledUserRegistrationExceptionMsg);
        }

        // Open registration is allowed
        // if we have an org invite token but no org user id, then throw an exception as we can't validate the token
        if (orgInviteTokenProvided && !orgUserId.HasValue)
        {
            throw new BadRequestException("Organization invite token cannot be validated without an organization user id.");
        }

        // if we have an org user id but no org invite token, then throw an exception as that isn't a supported flow
        if (orgUserId.HasValue && string.IsNullOrWhiteSpace(orgInviteToken))
        {
            throw new BadRequestException("Organization user id cannot be provided without an organization invite token.");
        }

        // If both orgInviteToken && orgUserId are missing, then proceed with open registration
    }

    /// <summary>
    /// Handles initializing the user with Email 2FA enabled if they are subject to an enabled 2FA organizational policy.
    /// </summary>
    /// <param name="orgUserId">The optional org user id</param>
    /// <param name="user">The newly created user object which could be modified</param>
    /// <returns>The organization user if one exists for the provided org user id, null otherwise</returns>
    private async Task<OrganizationUser?> SetUserEmail2FaIfOrgPolicyEnabledAsync(Guid? orgUserId, User user)
    {
        if (!orgUserId.HasValue)
        {
            return null;
        }

        var orgUser = await _organizationUserRepository.GetByIdAsync(orgUserId.Value);
        if (orgUser != null)
        {
            await SetUserEmail2FaIfOrgPolicyEnabledByOrgIdAsync(orgUser.OrganizationId, user);
        }
        return orgUser;
    }

    private async Task SendAppropriateWelcomeEmailAsync(User user, string initiationPath, Organization? organization)
    {
        var isFromMarketingWebsite = initiationPath.Contains("Secrets Manager trial");

        if (isFromMarketingWebsite)
        {
            await _mailService.SendTrialInitiationEmailAsync(user.Email);
        }
        else
        {
            await SendWelcomeEmailAsync(user, organization);
        }
    }

    public async Task<IdentityResult> RegisterUserViaEmailVerificationToken(User user, RegisterFinishData registerFinishData,
        string emailVerificationToken)
    {
        ValidateOpenRegistrationAllowed();
        await ValidateEmailDomainNotBlockedAsync(user.Email);

        var tokenable = ValidateRegistrationEmailVerificationTokenable(emailVerificationToken, user.Email);

        user.EmailVerified = WasRegistrationTokenSentByEmail(tokenable);
        user.Name = tokenable.Name;
        user.ApiKey = CoreHelpers.SecureRandomString(30); // API key can't be null.

        var reversePremiumTrialAssignment = _reversePremiumTrialEnrollment.Assign(
            user, RegistrationPath.EmailVerification, tokenable.RegistrationSource);

        var result = await _createUserCommand.CreateAsync(user, registerFinishData);
        if (result == IdentityResult.Success)
        {
            _reversePremiumTrialEnrollment.RecordEnrollment(reversePremiumTrialAssignment);
            await SendWelcomeEmailAsync(user);
        }

        return result;
    }

    public async Task<IdentityResult> RegisterUserViaEmailVerificationTokenAndOpenOrgInvite(
        User user, RegisterFinishData registerFinishData,
        string emailVerificationToken, OpenOrgInviteRequestModel openOrgInvite)
    {
        var validationResult = await _validateOrganizationInviteLinkQuery.ValidateAsync(
            openOrgInvite.OrganizationId, openOrgInvite.Code, user.Email);
        if (validationResult.IsError)
        {
            throw new BadRequestException("Invalid or expired organization invite link.");
        }

        await ValidateEmailDomainNotBlockedAsync(user.Email, openOrgInvite.OrganizationId);

        var tokenable = ValidateRegistrationEmailVerificationTokenable(emailVerificationToken, user.Email);

        await SetUserEmail2FaIfOrgPolicyEnabledByOrgIdAsync(openOrgInvite.OrganizationId, user);

        user.EmailVerified = WasRegistrationTokenSentByEmail(tokenable);
        user.Name = tokenable.Name;
        user.ApiKey = CoreHelpers.SecureRandomString(30); // API key can't be null.

        var reversePremiumTrialAssignment = _reversePremiumTrialEnrollment.Assign(
            user, RegistrationPath.EmailVerificationWithOpenOrganizationInvite);

        var result = await _createUserCommand.CreateAsync(user, registerFinishData);
        if (result == IdentityResult.Success)
        {
            _reversePremiumTrialEnrollment.RecordEnrollment(reversePremiumTrialAssignment);
            var organization = await _organizationRepository.GetByIdAsync(openOrgInvite.OrganizationId);
            await SendWelcomeEmailAsync(user, organization);
        }

        return result;
    }

    /// <summary>
    /// Parallel of <see cref="SetUserEmail2FaIfOrgPolicyEnabledAsync"/> for callers that already know
    /// the target organization id and have no OrganizationUser row to look up (e.g. open-org-invite,
    /// where the invite has not yet been accepted).
    /// </summary>
    private async Task SetUserEmail2FaIfOrgPolicyEnabledByOrgIdAsync(Guid organizationId, User user)
    {
        var twoFactorPolicy = await _policyQuery.RunAsync(organizationId, PolicyType.TwoFactorAuthentication);
        if (!twoFactorPolicy.Enabled)
        {
            return;
        }

        user.SetTwoFactorProviders(new Dictionary<TwoFactorProviderType, TwoFactorProvider>
        {
            [TwoFactorProviderType.Email] = new TwoFactorProvider
            {
                MetaData = new Dictionary<string, object> { ["Email"] = user.Email.ToLowerInvariant() },
                Enabled = true
            }
        });
        _userService.SetTwoFactorProvider(user, TwoFactorProviderType.Email);
    }

    public async Task<IdentityResult> RegisterUserViaOrganizationSponsoredFreeFamilyPlanInviteToken(User user, RegisterFinishData registerFinishData,
        string orgSponsoredFreeFamilyPlanInviteToken)
    {
        ValidateOpenRegistrationAllowed();
        await ValidateEmailDomainNotBlockedAsync(user.Email);
        await ValidateOrgSponsoredFreeFamilyPlanInviteToken(orgSponsoredFreeFamilyPlanInviteToken, user.Email);

        user.EmailVerified = true;
        user.ApiKey = CoreHelpers.SecureRandomString(30); // API key can't be null.

        var reversePremiumTrialAssignment = _reversePremiumTrialEnrollment.Assign(user, RegistrationPath.SponsoredFamilies);

        var result = await _createUserCommand.CreateAsync(user, registerFinishData);
        if (result == IdentityResult.Success)
        {
            _reversePremiumTrialEnrollment.RecordEnrollment(reversePremiumTrialAssignment);
            await SendWelcomeEmailAsync(user);
        }

        return result;
    }


    // TODO: in future, consider how we can consolidate base registration logic to reduce code duplication
    public async Task<IdentityResult> RegisterUserViaAcceptEmergencyAccessInviteToken(User user, RegisterFinishData registerFinishData,
        string acceptEmergencyAccessInviteToken, Guid acceptEmergencyAccessId)
    {
        ValidateOpenRegistrationAllowed();
        await ValidateEmailDomainNotBlockedAsync(user.Email);
        ValidateAcceptEmergencyAccessInviteToken(acceptEmergencyAccessInviteToken, acceptEmergencyAccessId, user.Email);

        user.EmailVerified = true;
        user.ApiKey = CoreHelpers.SecureRandomString(30); // API key can't be null.

        var reversePremiumTrialAssignment = _reversePremiumTrialEnrollment.Assign(user, RegistrationPath.EmergencyAccessInvite);

        var result = await _createUserCommand.CreateAsync(user, registerFinishData);
        if (result == IdentityResult.Success)
        {
            _reversePremiumTrialEnrollment.RecordEnrollment(reversePremiumTrialAssignment);
            await SendWelcomeEmailAsync(user);
        }

        return result;
    }

    public async Task<IdentityResult> RegisterUserViaProviderInviteToken(User user, RegisterFinishData registerFinishData,
        string providerInviteToken, Guid providerUserId)
    {
        ValidateOpenRegistrationAllowed();
        await ValidateEmailDomainNotBlockedAsync(user.Email);
        ValidateProviderInviteToken(providerInviteToken, providerUserId, user.Email);

        user.EmailVerified = true;
        user.ApiKey = CoreHelpers.SecureRandomString(30); // API key can't be null.

        var reversePremiumTrialAssignment = _reversePremiumTrialEnrollment.Assign(user, RegistrationPath.ProviderInvite);

        var result = await _createUserCommand.CreateAsync(user, registerFinishData);
        if (result == IdentityResult.Success)
        {
            _reversePremiumTrialEnrollment.RecordEnrollment(reversePremiumTrialAssignment);
            await SendWelcomeEmailAsync(user);
        }

        return result;
    }

    public async Task<IdentityResult> RegisterUserViaSalesAssistedToken(User user, RegisterFinishData registerFinishData,
        string salesAssistedToken)
    {
        // ValidateOpenRegistrationAllowed() is intentionally absent. When configured,
        // disableUserRegistration=true causes it to throw unconditionally. The
        // SalesAssistedRegistrationTokenable is the authorization for this path.
        await ValidateEmailDomainNotBlockedAsync(user.Email);

        var tokenable = ValidateSalesAssistedRegistrationTokenable(salesAssistedToken, user.Email);

        user.EmailVerified = true;
        user.Name = tokenable.Name;
        user.ApiKey = CoreHelpers.SecureRandomString(30); // API key can't be null.

        var reversePremiumTrialAssignment = _reversePremiumTrialEnrollment.Assign(user, RegistrationPath.SalesAssisted);

        var result = await _createUserCommand.CreateAsync(user, registerFinishData);
        if (result == IdentityResult.Success)
        {
            _reversePremiumTrialEnrollment.RecordEnrollment(reversePremiumTrialAssignment);
            await SendWelcomeEmailAsync(user);
        }

        return result;
    }

    private void ValidateOpenRegistrationAllowed()
    {
        // We validate open registration on send of initial email and here b/c a user could technically start the
        // account creation process while open registration is enabled and then finish it after it has been
        // disabled by the self hosted admin.
        if (_globalSettings.DisableUserRegistration)
        {
            throw new BadRequestException(_disabledUserRegistrationExceptionMsg);
        }
    }

    private async Task ValidateOrgSponsoredFreeFamilyPlanInviteToken(string orgSponsoredFreeFamilyPlanInviteToken, string userEmail)
    {
        var (valid, sponsorship) = await _validateRedemptionTokenCommand.ValidateRedemptionTokenAsync(orgSponsoredFreeFamilyPlanInviteToken, userEmail);

        if (!valid)
        {
            throw new BadRequestException("Invalid org sponsored free family plan token.");
        }
    }

    private void ValidateAcceptEmergencyAccessInviteToken(string acceptEmergencyAccessInviteToken, Guid acceptEmergencyAccessId, string userEmail)
    {
        _emergencyAccessInviteTokenDataFactory.TryUnprotect(acceptEmergencyAccessInviteToken, out var tokenable);
        if (tokenable == null || !tokenable.Valid || !tokenable.IsValid(acceptEmergencyAccessId, userEmail))
        {
            throw new BadRequestException("Invalid accept emergency access invite token.");
        }
    }

    private void ValidateProviderInviteToken(string providerInviteToken, Guid providerUserId, string userEmail)
    {
        if (!CoreHelpers.TokenIsValid("ProviderUserInvite", _providerServiceDataProtector, providerInviteToken, userEmail, providerUserId,
                _globalSettings.ProviderInviteExpirationHours))
        {
            throw new BadRequestException("Invalid provider invite token.");
        }
    }


    private RegistrationEmailVerificationTokenable ValidateRegistrationEmailVerificationTokenable(string emailVerificationToken, string userEmail)
    {
        _registrationEmailVerificationTokenDataFactory.TryUnprotect(emailVerificationToken, out var tokenable);
        if (tokenable == null || !tokenable.Valid || !tokenable.TokenIsValid(userEmail))
        {
            throw new BadRequestException("Invalid email verification token.");
        }

        return tokenable;
    }

    /// <summary>
    /// Returns true when the registration token was delivered by email. Only an emailed token proves
    /// that the registering user owns the email address; a token returned directly to the caller does not.
    /// Tokens without <see cref="RegistrationEmailVerificationTokenable.EmailSent"/> were issued before
    /// that property existed; at that time a token was emailed only when email verification was enabled.
    /// </summary>
    // TODO: PM-45479 - Drop the EnableEmailVerification fallback and the doc comment
    // sentence about tokens issued before EmailSent existed.
    private bool WasRegistrationTokenSentByEmail(RegistrationEmailVerificationTokenable tokenable) =>
        tokenable.EmailSent ?? _globalSettings.EnableEmailVerification;

    private SalesAssistedRegistrationTokenable ValidateSalesAssistedRegistrationTokenable(
        string salesAssistedToken, string email)
    {
        var tokenValidationError = SalesAssistedRegistrationTokenable.ValidateSalesAssistedRegistrationToken(
            _salesAssistedRegistrationTokenDataFactory, salesAssistedToken, email);

        if (tokenValidationError != null)
        {
            throw new BadRequestException(tokenValidationError.ErrorMessage);
        }

        _salesAssistedRegistrationTokenDataFactory.TryUnprotect(salesAssistedToken, out var tokenable);
        if (tokenable == null)
        {
            throw new BadRequestException(TokenableValidationError.InvalidToken.ErrorMessage);
        }

        return tokenable;
    }

    private async Task ValidateEmailDomainNotBlockedAsync(string email, Guid? excludeOrganizationId = null)
    {
        var emailDomain = EmailValidation.GetDomain(email);

        var isDomainBlocked = await _organizationDomainRepository.HasVerifiedDomainWithBlockClaimedDomainPolicyAsync(
            emailDomain, excludeOrganizationId);
        if (isDomainBlocked)
        {
            _logger.LogInformation(
                "User registration blocked by domain claim policy. Domain: {Domain}, ExcludedOrgId: {ExcludedOrgId}",
                emailDomain,
                excludeOrganizationId);
            throw new BadRequestException("This email address is claimed by an organization using Bitwarden.");
        }
    }

    /// <summary>
    /// We send different welcome emails depending on whether the user is joining a free/family or an enterprise organization. If information to populate the
    /// email isn't present we send the standard individual welcome email.
    /// </summary>
    /// <param name="user">Target user for the email</param>
    /// <param name="organization">this value is nullable</param>
    /// <returns></returns>
    private async Task SendWelcomeEmailAsync(User user, Organization? organization = null)
    {
        // Check if feature is enabled
        // TODO: Remove Feature flag: PM-28221
        if (!_featureService.IsEnabled(FeatureFlagKeys.MjmlWelcomeEmailTemplates))
        {
            await _mailService.SendWelcomeEmailAsync(user);
            return;
        }

        // Most emails are probably for non organization users so we default to that experience
        if (organization == null)
        {
            await _mailService.SendIndividualUserWelcomeEmailAsync(user);
        }
        // We need to make sure that the organization email has the correct data to display otherwise we just send the standard welcome email
        else if (!string.IsNullOrEmpty(organization.DisplayName()))
        {
            // If the organization is Free or Families plan, send families welcome email
            if (organization.PlanType.GetProductTier() is ProductTierType.Free or ProductTierType.Families)
            {
                await _mailService.SendFreeOrgOrFamilyOrgUserWelcomeEmailAsync(user, organization.DisplayName());
            }
            else
            {
                await _mailService.SendOrganizationUserWelcomeEmailAsync(user, organization.DisplayName());
            }
        }
        // If the organization data isn't present send the standard welcome email
        else
        {
            await _mailService.SendIndividualUserWelcomeEmailAsync(user);
        }
    }

    private async Task<Organization?> GetOrganizationUserOrganization(Guid orgUserId, OrganizationUser? orgUser = null)
    {
        var organizationUser = orgUser ?? await _organizationUserRepository.GetByIdAsync(orgUserId);
        if (organizationUser == null)
        {
            return null;
        }

        return await _organizationRepository.GetByIdAsync(organizationUser.OrganizationId);
    }
}
