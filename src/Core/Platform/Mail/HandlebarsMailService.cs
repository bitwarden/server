using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text.Json;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Entities.Provider;
using Bit.Core.AdminConsole.Models.Mail;
using Bit.Core.Auth.Entities;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models.Business;
using Bit.Core.Auth.Models.Mail;
using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Models.Mail;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.Models.Data.Organizations;
using Bit.Core.Models.Mail;
using Bit.Core.Models.Mail.Auth;
using Bit.Core.Models.Mail.Billing;
using Bit.Core.Models.Mail.FamiliesForEnterprise;
using Bit.Core.Models.Mail.Provider;
using Bit.Core.Platform.Mail.Delivery;
using Bit.Core.Platform.Mail.Enqueuing;
using Bit.Core.Platform.Mail.Mailer;
using Bit.Core.SecretsManager.Models.Mail;
using Bit.Core.Settings;
using Bit.Core.Utilities;
using Bit.Core.Vault.Models.Data;
using Core.Auth.Enums;
using HandlebarsDotNet;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;

namespace Bit.Core.Services.Mail;

[Obsolete("The IMailService has been deprecated in favor of the IMailer. All new emails should be sent with an IMailer implementation.")]
public class HandlebarsMailService : IMailService
{
    private const string Namespace = "Bit.Core.MailTemplates.Handlebars";
    private const string _utcTimeZoneDisplay = "UTC";
    private const string FailedTwoFactorAttemptCacheKeyFormat = "FailedTwoFactorAttemptEmail_{0}";

    private readonly GlobalSettings _globalSettings;
    private readonly IMailDeliveryService _mailDeliveryService;
    private readonly IMailEnqueuingService _mailEnqueuingService;
    private readonly IDistributedCache _distributedCache;
    private readonly ILogger<HandlebarsMailService> _logger;
    private readonly Dictionary<string, HandlebarsTemplate<object, object>> _templateCache = new();

    private bool _registeredHelpersAndPartials = false;

    public HandlebarsMailService(
        GlobalSettings globalSettings,
        IMailDeliveryService mailDeliveryService,
        IMailEnqueuingService mailEnqueuingService,
        IDistributedCache distributedCache,
        ILogger<HandlebarsMailService> logger)
    {
        _globalSettings = globalSettings;
        _mailDeliveryService = mailDeliveryService;
        _mailEnqueuingService = mailEnqueuingService;
        _distributedCache = distributedCache;
        _logger = logger;
    }

    public async Task SendVerifyEmailEmailAsync(string email, Guid userId, string token)
    {
        var message = CreateDefaultMessage("Verify Your Email", email);
        var model = new VerifyEmailModel
        {
            Token = WebUtility.UrlEncode(token),
            UserId = userId,
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName
        };
        await AddMessageContentAsync(message, "Auth.VerifyEmail", model);
        message.MetaData.Add("SendGridBypassListManagement", true);
        message.Category = "VerifyEmail";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendRegistrationVerificationEmailAsync(string email, string token, string? fromMarketing,
        string? sealedOpenOrgInviteData = null, string? culture = null)
    {
        var message = CreateDefaultMessage(
            IsSpanish(culture) ? "Verifica tu correo electrónico" : "Verify Your Email", email);
        var model = new RegisterVerifyEmail
        {
            Token = WebUtility.UrlEncode(token),
            Email = WebUtility.UrlEncode(email),
            WebVaultUrl = _globalSettings.BaseServiceUri.Vault,
            SiteName = _globalSettings.SiteName,
            FromMarketing = WebUtility.UrlEncode(fromMarketing),
            SealedOpenOrgInviteData = WebUtility.UrlEncode(sealedOpenOrgInviteData),
        };
        await AddMessageContentAsync(message, "Auth.RegistrationVerifyEmail", model, culture);
        message.MetaData.Add("SendGridBypassListManagement", true);
        message.Category = "VerifyEmail";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendTrialInitiationSignupEmailAsync(
        bool isExistingUser,
        string email,
        string token,
        ProductTierType productTier,
        IEnumerable<ProductType> products,
        int trialLength,
        bool paymentOptional = false)
    {
        var message = CreateDefaultMessage("Verify your email", email);
        var model = new TrialInitiationVerifyEmail
        {
            IsExistingUser = isExistingUser,
            Token = WebUtility.UrlEncode(token),
            Email = WebUtility.UrlEncode(email),
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName,
            ProductTier = productTier,
            Product = products,
            TrialLength = trialLength,
            PaymentOptional = paymentOptional
        };
        await AddMessageContentAsync(message, "Billing.TrialInitiationVerifyEmail", model);
        message.MetaData.Add("SendGridBypassListManagement", true);
        message.Category = "VerifyEmail";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendVerifyDeleteEmailAsync(string email, Guid userId, string token)
    {
        var message = CreateDefaultMessage("Delete Your Account", email);
        var model = new VerifyDeleteModel
        {
            Token = WebUtility.UrlEncode(token),
            UserId = userId,
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName,
            Email = email,
            EmailEncoded = WebUtility.UrlEncode(email)
        };
        await AddMessageContentAsync(message, "Auth.VerifyDelete", model);
        message.MetaData.Add("SendGridBypassListManagement", true);
        message.Category = "VerifyDelete";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendCannotDeleteClaimedAccountEmailAsync(string email)
    {
        var message = CreateDefaultMessage("Delete your account", email);
        var model = new CannotDeleteClaimedAccountViewModel
        {
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName,
        };
        await AddMessageContentAsync(message, "AdminConsole.CannotDeleteClaimedAccount", model);
        message.Category = "CannotDeleteClaimedAccount";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendChangeEmailAlreadyExistsEmailAsync(string fromEmail, string toEmail)
    {
        var message = CreateDefaultMessage("Your Email Change", toEmail);
        var model = new ChangeEmailExistsViewModel
        {
            FromEmail = fromEmail,
            ToEmail = toEmail,
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName
        };
        await AddMessageContentAsync(message, "ChangeEmailAlreadyExists", model);
        message.Category = "ChangeEmailAlreadyExists";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendChangeEmailEmailAsync(string newEmailAddress, string token)
    {
        var message = CreateDefaultMessage("Your Email Change", newEmailAddress);
        var model = new UserVerificationEmailTokenViewModel
        {
            Token = token,
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName
        };
        await AddMessageContentAsync(message, "ChangeEmail", model);
        message.MetaData.Add("SendGridBypassListManagement", true);
        message.Category = "ChangeEmail";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendTwoFactorEmailAsync(string email, string accountEmail, string token, string deviceIp, string deviceType, TwoFactorEmailPurpose purpose)
    {
        var message = CreateDefaultMessage("Your Bitwarden Verification Code", email);
        var requestDateTime = DateTime.UtcNow;
        var model = new TwoFactorEmailTokenViewModel
        {
            Token = token,
            EmailTotpAction = (purpose == TwoFactorEmailPurpose.Setup) ? "setting up two-step login" : "logging in",
            AccountEmail = accountEmail,
            TheDate = requestDateTime.ToLongDateString(),
            TheTime = requestDateTime.ToShortTimeString(),
            TimeZone = _utcTimeZoneDisplay,
            DeviceIp = deviceIp,
            DeviceType = deviceType,
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName,
            // We only want to remind users to set up 2FA if they're getting a new device verification email.
            // For login with 2FA, and setup of 2FA, we do not want to show the reminder because users are already doing so.
            DisplayTwoFactorReminder = purpose == TwoFactorEmailPurpose.NewDeviceVerification
        };
        await AddMessageContentAsync(message, "Auth.TwoFactorEmail", model);
        message.MetaData.Add("SendGridBypassListManagement", true);
        message.Category = "TwoFactorEmail";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendSendEmailOtpEmailAsync(string email, string token, string subject)
    {
        var message = CreateDefaultMessage(subject, email);
        var requestDateTime = DateTime.UtcNow;
        var model = new DefaultEmailOtpViewModel
        {
            Token = token,
            Expiry = "5", // This should be configured through the OTPDefaultTokenProviderOptions but for now we will hardcode it to 5 minutes.
            TheDate = requestDateTime.ToLongDateString(),
            TheTime = requestDateTime.ToShortTimeString(),
            TimeZone = _utcTimeZoneDisplay,
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName,
        };
        await AddMessageContentAsync(message, "Auth.SendAccessEmailOtpEmail", model);
        message.MetaData.Add("SendGridBypassListManagement", true);
        // TODO - PM-25380 change to string constant
        message.Category = "SendEmailOtp";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendFailedTwoFactorAttemptEmailAsync(string email, TwoFactorProviderType failedType, DateTime utcNow, string ip)
    {
        // Check if we've sent this email within the last hour
        var cacheKey = string.Format(FailedTwoFactorAttemptCacheKeyFormat, email);
        var cachedValue = await _distributedCache.GetAsync(cacheKey);

        if (cachedValue != null)
        {
            // Email was already sent within the last hour, skip sending
            return;
        }

        var message = CreateDefaultMessage("Failed two-step login attempt detected", email);
        var model = new FailedAuthAttemptModel()
        {
            TheDate = utcNow.ToLongDateString(),
            TheTime = utcNow.ToShortTimeString(),
            TimeZone = _utcTimeZoneDisplay,
            IpAddress = ip,
            AffectedEmail = email,
            TwoFactorType = failedType,
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash

        };
        await AddMessageContentAsync(message, "Auth.FailedTwoFactorAttempt", model);
        message.Category = "FailedTwoFactorAttempt";
        await _mailDeliveryService.SendEmailAsync(message);

        // Set cache entry with 1 hour expiration to prevent sending again
        var cacheOptions = new DistributedCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1)
        };
        await _distributedCache.SetAsync(cacheKey, [1], cacheOptions);
    }

    public async Task SendMasterPasswordHintEmailAsync(string email, string hint)
    {
        var message = CreateDefaultMessage("Your Master Password Hint", email);
        var model = new MasterPasswordHintViewModel
        {
            Hint = CoreHelpers.SanitizeForEmail(hint),
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName
        };
        await AddMessageContentAsync(message, "Auth.MasterPasswordHint", model);
        message.Category = "MasterPasswordHint";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendNoMasterPasswordHintEmailAsync(string email)
    {
        var message = CreateDefaultMessage("Your Master Password Hint", email);
        var model = new BaseMailModel
        {
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName
        };
        await AddMessageContentAsync(message, "Auth.NoMasterPasswordHint", model);
        message.Category = "NoMasterPasswordHint";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendOrganizationAutoscaledEmailAsync(Organization organization, int initialSeatCount, IEnumerable<string> ownerEmails)
    {
        Debug.Assert(organization.Seats.HasValue, "Organization is expected to have a non-null value for seats at the time of sending this email");
        var message = CreateDefaultMessage($"{organization.DisplayName()} Seat Count Has Increased", ownerEmails);
        var model = new OrganizationSeatsAutoscaledViewModel
        {
            InitialSeatCount = initialSeatCount,
            CurrentSeatCount = organization.Seats.Value,
            VaultSubscriptionUrl = GetCloudVaultSubscriptionUrl(organization.Id)
        };

        await AddMessageContentAsync(message, "OrganizationSeatsAutoscaled", model);
        message.Category = "OrganizationSeatsAutoscaled";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendOrganizationMaxSeatLimitReachedEmailAsync(Organization organization, int maxSeatCount, IEnumerable<string> ownerEmails)
    {
        var message = CreateDefaultMessage($"{organization.DisplayName()} seat limit reached", ownerEmails);
        var model = new OrganizationSeatsMaxReachedViewModel
        {
            MaxSeatCount = maxSeatCount,
            VaultSubscriptionUrl = GetCloudVaultSubscriptionUrl(organization.Id),
            OrganizationName = CoreHelpers.PreventEmailAutoLinking(organization.DisplayName())
        };

        await AddMessageContentAsync(message, "OrganizationSeatsMaxReached", model);
        message.Category = "OrganizationSeatsMaxReached";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendOrganizationAcceptedEmailAsync(Organization organization, string userIdentifier,
        IEnumerable<string> adminEmails, bool hasAccessSecretsManager = false)
    {
        var message = CreateDefaultMessage($"Action required: {userIdentifier} needs to be confirmed", adminEmails);
        var model = new OrganizationUserAcceptedViewModel
        {
            OrganizationId = organization.Id,
            OrganizationName = CoreHelpers.SanitizeForEmail(organization.DisplayName()),
            UserIdentifier = userIdentifier,
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName
        };
        await AddMessageContentAsync(message, "OrganizationUserAccepted", model);
        message.Category = "OrganizationUserAccepted";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendOrganizationConfirmedEmailAsync(string organizationName, string email, bool hasAccessSecretsManager = false)
    {
        var message = CreateDefaultMessage($"You have been confirmed to {organizationName}", email);
        var model = new OrganizationUserConfirmedViewModel
        {
            TitleFirst = "You're confirmed as a member of ",
            TitleSecondBold = CoreHelpers.SanitizeForEmail(organizationName),
            TitleThird = "!",
            OrganizationName = CoreHelpers.SanitizeForEmail(organizationName),
            WebVaultUrl = hasAccessSecretsManager
                ? _globalSettings.BaseServiceUri.VaultWithHashAndSecretManagerProduct
                : _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName
        };
        await AddMessageContentAsync(message, "OrganizationUserConfirmed", model);
        message.Category = "OrganizationUserConfirmed";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendOrganizationInviteEmailsAsync(OrganizationInvitesInfo orgInvitesInfo)
    {
        var messageModels = orgInvitesInfo.OrgUserTokenPairs.Select(orgUserTokenPair =>
        {
            Debug.Assert(orgUserTokenPair.OrgUser.Email is not null);

            var orgUserInviteViewModel = OrganizationUserInvitedViewModel.CreateFromInviteInfo(orgInvitesInfo, orgUserTokenPair.OrgUser,
                orgUserTokenPair.Token, _globalSettings);

            return CreateMessage(orgUserTokenPair.OrgUser.Email, orgUserInviteViewModel);
        });

        await EnqueueMailAsync(messageModels);
        return;

        MailQueueMessage CreateMessage(string email, OrganizationUserInvitedViewModel model)
        {
            ArgumentNullException.ThrowIfNull(model);

            var subject = model! switch
            {
                { IsFreeOrg: true, OrgUserHasExistingUser: true } => "You have been invited to a Bitwarden vault",
                { IsFreeOrg: true, OrgUserHasExistingUser: false } => "You have been invited to Bitwarden Password Manager",
                { IsFreeOrg: false, OrgUserHasExistingUser: true } => $"{model.OrganizationName} invited you to their Bitwarden vault",
                { IsFreeOrg: false, OrgUserHasExistingUser: false } => $"{model.OrganizationName} set up a Bitwarden account for you"
            };

            var message = CreateDefaultMessage(subject, email);

            return new MailQueueMessage(message, "OrganizationUserInvited", model);
        }
    }

    public async Task SendUpdatedOrganizationInviteEmailsAsync(OrganizationInvitesInfo orgInvitesInfo)
    {
        var messageModels = orgInvitesInfo.OrgUserTokenPairs.Select(orgUserTokenPair =>
        {
            Debug.Assert(orgUserTokenPair.OrgUser.Email is not null);

            var userHasExistingUser = orgInvitesInfo.OrgUserHasExistingUserDict[orgUserTokenPair.OrgUser.Id];
            var organizationName = orgInvitesInfo.OrganizationName;

            var spanish = IsSpanish(orgInvitesInfo.Culture);
            var (subject, templateName, buttonText) = spanish
                ? GetUpdatedInviteTemplateInfoEs(orgInvitesInfo.PlanType, userHasExistingUser, organizationName)
                : GetUpdatedInviteTemplateInfo(orgInvitesInfo.PlanType, userHasExistingUser, organizationName);

            var url = BuildInvitationUrl(orgInvitesInfo, orgUserTokenPair.OrgUser, orgUserTokenPair.Token);
            var expiration = orgUserTokenPair.Token.ExpirationDate;
            var expirationDate = spanish
                ? $"{expiration.ToString("D", SpanishCulture)} {expiration.ToString("t", SpanishCulture)} UTC"
                : $"{expiration.ToLongDateString()} {expiration.ToShortTimeString()} UTC";

            var message = CreateDefaultMessage(subject, orgUserTokenPair.OrgUser.Email);

            return new MailQueueMessage(message, templateName, new
            {
                OrganizationName = organizationName,
                Email = orgUserTokenPair.OrgUser.Email,
                ExpirationDate = expirationDate,
                Url = url,
                ButtonText = buttonText,
                InviterEmail = orgInvitesInfo.InviterEmail,
                CurrentYear = DateTime.UtcNow.Year.ToString()
            })
            {
                Culture = spanish ? orgInvitesInfo.Culture : null,
            };
        });

        await EnqueueMailAsync(messageModels);
    }

    public async Task SendOrganizationInviteReminderEmailsAsync(OrganizationInvitesInfo orgInvitesInfo, int reminderNumber)
    {
        var messageModels = orgInvitesInfo.OrgUserTokenPairs.Select(orgUserTokenPair =>
        {
            Debug.Assert(orgUserTokenPair.OrgUser.Email is not null);

            var organizationName = CoreHelpers.PreventEmailAutoLinking(orgInvitesInfo.OrganizationName);

            var (subject, templateName) = reminderNumber switch
            {
                1 => ($"Reminder: You're invited to join {orgInvitesInfo.OrganizationName} on Bitwarden",
                    "AdminConsole.OrganizationInvite.OrganizationInviteReminder1View"),
                2 => ($"Don't miss out: Your {orgInvitesInfo.OrganizationName} invite is still waiting",
                    "AdminConsole.OrganizationInvite.OrganizationInviteReminder2View"),
                3 => ($"Last chance: Your {orgInvitesInfo.OrganizationName} invite is about to expire",
                    "AdminConsole.OrganizationInvite.OrganizationInviteReminder3View"),
                _ => throw new ArgumentOutOfRangeException(nameof(reminderNumber), reminderNumber,
                    "Reminder number must be 1, 2, or 3.")
            };

            var url = BuildInvitationUrl(orgInvitesInfo, orgUserTokenPair.OrgUser, orgUserTokenPair.Token);
            var expirationDate = $"{orgUserTokenPair.Token.ExpirationDate.ToLongDateString()} {orgUserTokenPair.Token.ExpirationDate.ToShortTimeString()} UTC";

            var message = CreateDefaultMessage(subject, orgUserTokenPair.OrgUser.Email);

            return new MailQueueMessage(message, templateName, new
            {
                OrganizationName = organizationName,
                Email = orgUserTokenPair.OrgUser.Email,
                ExpirationDate = expirationDate,
                Url = url,
                InviterEmail = orgInvitesInfo.InviterEmail,
                CurrentYear = DateTime.UtcNow.Year.ToString()
            });
        });

        await EnqueueMailAsync(messageModels);
    }

    public async Task SendUpdatedOrganizationConfirmedEmailAsync(Organization organization, string userEmail, bool accessSecretsManager = false)
    {
        var organizationName = organization.DisplayName();
        var webVaultUrl = accessSecretsManager
            ? _globalSettings.BaseServiceUri.VaultWithHashAndSecretManagerProduct
            : _globalSettings.BaseServiceUri.VaultWithHash;

        var templateName = IsEnterpriseOrTeamsPlan(organization.PlanType)
            ? "AdminConsole.OrganizationConfirmation.OrganizationConfirmationEnterpriseTeamsView"
            : "AdminConsole.OrganizationConfirmation.OrganizationConfirmationFamilyFreeView";

        var message = CreateDefaultMessage($"You can now access items from {organizationName}", userEmail);

        var queueMessage = new MailQueueMessage(message, templateName, new
        {
            OrganizationName = organizationName,
            TitleFirst = "You're confirmed as a member of ",
            TitleSecondBold = organizationName,
            TitleThird = "!",
            WebVaultUrl = webVaultUrl,
            CurrentYear = DateTime.UtcNow.Year.ToString()
        });
        queueMessage.Category = "OrganizationUserConfirmed";

        await EnqueueMailAsync(queueMessage);
    }

    public async Task SendOrganizationUserRevokedForTwoFactorPolicyEmailAsync(string organizationName, string email)
    {
        var message = CreateDefaultMessage($"You have been revoked from {organizationName}", email);
        var model = new OrganizationUserRevokedForPolicyTwoFactorViewModel
        {
            OrganizationName = CoreHelpers.SanitizeForEmail(organizationName),
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName
        };
        await AddMessageContentAsync(message, "AdminConsole.OrganizationUserRevokedForTwoFactorPolicy", model);
        message.Category = "OrganizationUserRevokedForTwoFactorPolicy";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    // TODO: DO NOT move to IMailer implementation: PM-27852
    [Obsolete("Use SendIndividualUserWelcomeEmailAsync instead")]
    public async Task SendWelcomeEmailAsync(User user)
    {
        var message = CreateDefaultMessage(LocalizedWelcomeSubject(user.Culture), user.Email);
        var model = new BaseMailModel
        {
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName
        };
        await AddMessageContentAsync(message, "Welcome", model, user.Culture);
        message.Category = "Welcome";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    // TODO: Move to IMailer implementation: PM-27852
    public async Task SendIndividualUserWelcomeEmailAsync(User user)
    {
        var message = CreateDefaultMessage(LocalizedWelcomeSubject(user.Culture), user.Email);
        var model = new BaseMailModel
        {
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName
        };
        await AddMessageContentAsync(message, "MJML.Auth.Onboarding.welcome-individual-user", model, user.Culture);
        message.Category = "Welcome";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    // TODO: Move to IMailer implementation: PM-27852
    public async Task SendOrganizationUserWelcomeEmailAsync(User user, string organizationName)
    {
        var message = CreateDefaultMessage(LocalizedWelcomeSubject(user.Culture), user.Email);
        var model = new OrganizationWelcomeEmailViewModel
        {
            OrganizationName = CoreHelpers.SanitizeForEmail(organizationName),
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName
        };
        await AddMessageContentAsync(message, "MJML.Auth.Onboarding.welcome-org-user", model, user.Culture);
        message.Category = "Welcome";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    // TODO: Move to IMailer implementation: PM-27852
    public async Task SendFreeOrgOrFamilyOrgUserWelcomeEmailAsync(User user, string familyOrganizationName)
    {
        var message = CreateDefaultMessage(LocalizedWelcomeSubject(user.Culture), user.Email);
        var model = new OrganizationWelcomeEmailViewModel
        {
            OrganizationName = CoreHelpers.SanitizeForEmail(familyOrganizationName),
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName
        };
        await AddMessageContentAsync(message, "MJML.Auth.Onboarding.welcome-family-user", model, user.Culture);
        message.Category = "Welcome";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendTrialInitiationEmailAsync(string userEmail)
    {
        var message = CreateDefaultMessage("Welcome to Bitwarden; 3 steps to get started!", userEmail);
        var model = new BaseMailModel
        {
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHashAndSecretManagerProduct,
            SiteName = _globalSettings.SiteName
        };
        await AddMessageContentAsync(message, "TrialInitiation", model);
        message.Category = "Welcome";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendInitiateDeletProviderEmailAsync(string email, Provider provider, string token)
    {
        var message = CreateDefaultMessage("Request to Delete Your Provider", email);
        var model = new ProviderInitiateDeleteModel
        {
            Token = WebUtility.UrlEncode(token),
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName,
            ProviderId = provider.Id,
            ProviderName = CoreHelpers.SanitizeForEmail(provider.DisplayName()!),
            ProviderNameUrlEncoded = WebUtility.UrlEncode(provider.Name),
            ProviderBillingEmail = provider.BillingEmail,
            ProviderCreationDate = provider.CreationDate.ToLongDateString(),
            ProviderCreationTime = provider.CreationDate.ToShortTimeString(),
            TimeZone = _utcTimeZoneDisplay,
        };
        await AddMessageContentAsync(message, "Provider.InitiateDeleteProvider", model);
        message.MetaData.Add("SendGridBypassListManagement", true);
        message.Category = "InitiateDeleteProvider";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendPasswordlessSignInAsync(string returnUrl, string token, string email)
    {
        var message = CreateDefaultMessage("[Admin] Continue Logging In", email);
        var url = CoreHelpers.ExtendQuery(new Uri($"{_globalSettings.BaseServiceUri.Admin}/login/confirm"),
            new Dictionary<string, string>
            {
                ["returnUrl"] = returnUrl,
                ["email"] = email,
                ["token"] = token,
            });
        var model = new PasswordlessSignInModel
        {
            Url = url.OriginalString
        };
        await AddMessageContentAsync(message, "Auth.PasswordlessSignIn", model);
        message.Category = "PasswordlessSignIn";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendInvoiceUpcoming(
        string email,
        decimal amount,
        DateTime dueDate,
        List<string> items,
        bool mentionInvoices) => await SendInvoiceUpcoming(new List<string> { email }, amount, dueDate, items, mentionInvoices);

    public async Task SendInvoiceUpcoming(
        IEnumerable<string> emails,
        decimal amount,
        DateTime dueDate,
        List<string> items,
        bool mentionInvoices)
    {
        var message = CreateDefaultMessage("Your Subscription Will Renew Soon", emails);
        var model = new InvoiceUpcomingViewModel
        {
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName,
            AmountDue = amount,
            DueDate = dueDate,
            Items = items,
            MentionInvoices = mentionInvoices
        };
        await AddMessageContentAsync(message, "InvoiceUpcoming", model);
        message.Category = "InvoiceUpcoming";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendProviderInvoiceUpcoming(
        IEnumerable<string> emails,
        decimal amount,
        DateTime dueDate,
        List<string> items,
        string? collectionMethod = null,
        bool hasPaymentMethod = true,
        string? paymentMethodDescription = null)
    {
        var message = CreateDefaultMessage("Your upcoming Bitwarden invoice", emails);
        var model = new InvoiceUpcomingViewModel
        {
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName,
            AmountDue = amount,
            DueDate = dueDate,
            Items = items,
            MentionInvoices = false,
            CollectionMethod = collectionMethod,
            HasPaymentMethod = hasPaymentMethod,
            PaymentMethodDescription = paymentMethodDescription
        };
        await AddMessageContentAsync(message, "ProviderInvoiceUpcoming", model);
        message.Category = "ProviderInvoiceUpcoming";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendPaymentFailedAsync(string email, decimal amount, bool mentionInvoices)
    {
        var message = CreateDefaultMessage("Payment Failed", email);
        var model = new PaymentFailedViewModel
        {
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName,
            Amount = amount,
            MentionInvoices = mentionInvoices
        };
        await AddMessageContentAsync(message, "PaymentFailed", model);
        message.Category = "PaymentFailed";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendAddedCreditAsync(string email, decimal amount)
    {
        var message = CreateDefaultMessage("Account Credit Payment Processed", email);
        var model = new AddedCreditViewModel
        {
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName,
            Amount = amount
        };
        await AddMessageContentAsync(message, "AddedCredit", model);
        message.Category = "AddedCredit";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendLicenseExpiredAsync(IEnumerable<string> emails, string? organizationName = null)
    {
        var message = CreateDefaultMessage("License expired", emails);
        var model = new LicenseExpiredViewModel();
        if (organizationName != null)
        {
            model.OrganizationName = CoreHelpers.PreventEmailAutoLinking(organizationName);
        }
        await AddMessageContentAsync(message, "LicenseExpired", model);
        message.Category = "LicenseExpired";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendRequestSMAccessToAdminEmailAsync(IEnumerable<string> emails, string organizationName, string requestingUserName, string emailContent)
    {
        var message = CreateDefaultMessage("Access Requested for Secrets Manager", emails);
        var model = new RequestSecretsManagerAccessViewModel
        {
            OrgName = CoreHelpers.SanitizeForEmail(organizationName),
            UserNameRequestingAccess = CoreHelpers.SanitizeForEmail(requestingUserName),
            EmailContent = CoreHelpers.SanitizeForEmail(emailContent),
        };
        await AddMessageContentAsync(message, "SecretsManagerAccessRequest", model);
        message.Category = "SecretsManagerAccessRequest";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendClaimedDomainUserEmailAsync(ClaimedUserDomainClaimedEmails emailList)
    {
        await EnqueueMailAsync(emailList.EmailList.Select(email =>
            CreateMessage(email, emailList.Organization, emailList.DomainName)));
        return;

        MailQueueMessage CreateMessage(string emailAddress, Organization org, string domainName) =>
            new(CreateDefaultMessage($"Important update to your Bitwarden account", emailAddress),
                "AdminConsole.DomainClaimedByOrganization",
                new ClaimedDomainUserNotificationViewModel
                {
                    TitleFirst = $"Important update to your<br>Bitwarden account",
                    OrganizationName = CoreHelpers.SanitizeForEmail(org.DisplayName()),
                    DomainName = domainName,
                    EmailDomain = emailAddress.Split('@').LastOrDefault() ?? "",
                    UserEmail = emailAddress
                });
    }

    public async Task SendNewDeviceLoggedInEmail(string email, string deviceType, DateTime timestamp, string ip)
    {
        var message = CreateDefaultMessage($"New Device Logged In From {deviceType}", email);
        var model = new NewDeviceLoggedInModel
        {
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName,
            DeviceType = deviceType,
            TheDate = timestamp.ToLongDateString(),
            TheTime = timestamp.ToString("hh:mm:ss tt"),
            TimeZone = _utcTimeZoneDisplay,
            IpAddress = ip
        };
        await AddMessageContentAsync(message, "NewDeviceLoggedIn", model);
        message.Category = "NewDeviceLoggedIn";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendRecoverTwoFactorEmail(string email, DateTime timestamp, string ip)
    {
        var message = CreateDefaultMessage($"Recover 2FA From {ip}", email);
        var model = new RecoverTwoFactorModel
        {
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName,
            TheDate = timestamp.ToLongDateString(),
            TheTime = timestamp.ToShortTimeString(),
            TimeZone = _utcTimeZoneDisplay,
            IpAddress = ip
        };
        await AddMessageContentAsync(message, "Auth.RecoverTwoFactor", model);
        message.Category = "RecoverTwoFactor";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendOrganizationUserRevokedForPolicySingleOrgEmailAsync(string organizationName, string email)
    {
        var message = CreateDefaultMessage($"You have been revoked from {organizationName}", email);
        var model = new OrganizationUserRevokedForPolicySingleOrgViewModel
        {
            OrganizationName = CoreHelpers.SanitizeForEmail(organizationName),
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName
        };
        await AddMessageContentAsync(message, "AdminConsole.OrganizationUserRevokedForSingleOrgPolicy", model);
        message.Category = "OrganizationUserRevokedForSingleOrgPolicy";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendEnqueuedMailMessageAsync(IMailQueueMessage queueMessage)
    {
        var message = CreateDefaultMessage(queueMessage.Subject, queueMessage.ToEmails);
        message.BccEmails = queueMessage.BccEmails;
        message.Category = queueMessage.Category;
        await AddMessageContentAsync(message, queueMessage.TemplateName, queueMessage.Model, queueMessage.Culture);
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendAdminResetPasswordEmailAsync(string email, string? userName, string orgName, bool resetMasterPassword, bool resetTwoFactor)
    {
        var message = CreateDefaultMessage($"{orgName} has initiated account recovery", email);
        var model = new AdminResetPasswordViewModel()
        {
            UserName = email,
            OrgName = CoreHelpers.SanitizeForEmail(orgName),
            ResetMasterPassword = resetMasterPassword,
            ResetTwoFactor = resetTwoFactor,
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName,
        };
        await AddMessageContentAsync(message, "AdminResetPassword", model);
        message.Category = "AdminResetPassword";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    /// <summary>
    /// Whether <paramref name="culture"/> resolves to the Spanish ("es") templates.
    /// Callers only pass a non-default culture when the localized-mailer-emails feature flag is enabled: request
    /// cultures are resolved behind the flag, and the welcome emails go to newly registered users, whose culture is
    /// the default "en-US" unless registration set it behind the flag.
    /// </summary>
    private static bool IsSpanish(string? culture) => MailCulture.GetCandidates(culture).Contains("es");

    private static string LocalizedWelcomeSubject(string? culture) =>
        IsSpanish(culture) ? "¡Te damos la bienvenida a Bitwarden!" : "Welcome to Bitwarden!";

    private Task EnqueueMailAsync(IMailQueueMessage queueMessage) =>
        _mailEnqueuingService.EnqueueAsync(queueMessage, SendEnqueuedMailMessageAsync);

    private Task EnqueueMailAsync(IEnumerable<IMailQueueMessage> queueMessages) =>
        _mailEnqueuingService.EnqueueManyAsync(queueMessages, SendEnqueuedMailMessageAsync);

    private static (string Subject, string TemplateName, string ButtonText) GetUpdatedInviteTemplateInfo(
        PlanType planType, bool userHasExistingUser, string organizationName)
    {
        const string newUserSubject = "set up a Bitwarden account for you";
        const string newUserButton = "Finish account setup";
        const string existingUserSubject = "invited you to their Bitwarden vault";
        const string existingUserButton = "Accept invitation";

        if (IsEnterpriseOrTeamsPlan(planType))
        {
            return userHasExistingUser
                ? ($"{organizationName} {existingUserSubject}",
                    "AdminConsole.OrganizationInvite.OrganizationInviteEnterpriseTeamsExistingUserView",
                    existingUserButton)
                : ($"{organizationName} {newUserSubject}",
                    "AdminConsole.OrganizationInvite.OrganizationInviteEnterpriseTeamsNewUserView",
                    newUserButton);
        }

        if (IsFamiliesPlan(planType))
        {
            return userHasExistingUser
                ? ($"{organizationName} {existingUserSubject}",
                    "AdminConsole.OrganizationInvite.OrganizationInviteFamiliesExistingUserView",
                    existingUserButton)
                : ($"{organizationName} {newUserSubject}",
                    "AdminConsole.OrganizationInvite.OrganizationInviteFamiliesNewUserView",
                    newUserButton);
        }

        return (userHasExistingUser
                ? "You have been invited to a Bitwarden vault"
                : "You have been invited to Bitwarden Password Manager",
            "AdminConsole.OrganizationInvite.OrganizationInviteFreeView",
            existingUserButton);
    }

    private static readonly CultureInfo SpanishCulture = CultureInfo.GetCultureInfo("es");

    /// <summary>
    /// Neutral Spanish counterpart of <see cref="GetUpdatedInviteTemplateInfo"/>. The template names are the same;
    /// the localized "*.es" templates are picked when rendering with the invite's culture.
    /// </summary>
    private static (string Subject, string TemplateName, string ButtonText) GetUpdatedInviteTemplateInfoEs(
        PlanType planType, bool userHasExistingUser, string organizationName)
    {
        var (_, templateName, _) = GetUpdatedInviteTemplateInfo(planType, userHasExistingUser, organizationName);
        const string newUserButton = "Completar la configuración de la cuenta";
        const string existingUserButton = "Aceptar invitación";

        if (IsEnterpriseOrTeamsPlan(planType) || IsFamiliesPlan(planType))
        {
            return userHasExistingUser
                ? ($"{organizationName} te invitó a su caja fuerte de Bitwarden", templateName, existingUserButton)
                : ($"{organizationName} configuró una cuenta de Bitwarden para ti", templateName, newUserButton);
        }

        return (userHasExistingUser
                ? "Recibiste una invitación a una caja fuerte de Bitwarden"
                : "Recibiste una invitación a Bitwarden Password Manager",
            templateName,
            existingUserButton);
    }

    private static bool IsEnterpriseOrTeamsPlan(PlanType planType)
    {
        return planType switch
        {
            PlanType.TeamsMonthly2019 or
            PlanType.TeamsAnnually2019 or
            PlanType.TeamsMonthly2020 or
            PlanType.TeamsAnnually2020 or
            PlanType.TeamsMonthly2023 or
            PlanType.TeamsAnnually2023 or
            PlanType.TeamsStarter2023 or
            PlanType.TeamsMonthly or
            PlanType.TeamsAnnually or
            PlanType.TeamsStarter or
            PlanType.EnterpriseMonthly2019 or
            PlanType.EnterpriseAnnually2019 or
            PlanType.EnterpriseMonthly2020 or
            PlanType.EnterpriseAnnually2020 or
            PlanType.EnterpriseMonthly2023 or
            PlanType.EnterpriseAnnually2023 or
            PlanType.EnterpriseMonthly or
            PlanType.EnterpriseAnnually or
            PlanType.Custom => true,
            _ => false
        };
    }

    private static bool IsFamiliesPlan(PlanType planType)
    {
        return planType switch
        {
            PlanType.FamiliesAnnually2019 or
            PlanType.FamiliesAnnually2025 or
            PlanType.FamiliesAnnually => true,
            _ => false
        };
    }

    private string BuildInvitationUrl(OrganizationInvitesInfo orgInvitesInfo, OrganizationUser orgUser, ExpiringToken token)
    {
        var baseUrl = $"{_globalSettings.BaseServiceUri.VaultWithHash}/accept-organization";
        var queryParams = new List<string>
        {
            $"organizationId={orgUser.OrganizationId}",
            $"organizationUserId={orgUser.Id}",
            $"email={WebUtility.UrlEncode(orgUser.Email)}",
            $"organizationName={WebUtility.UrlEncode(orgInvitesInfo.OrganizationName)}",
            $"token={WebUtility.UrlEncode(token.Token)}",
            $"initOrganization={orgInvitesInfo.InitOrganization}",
            $"orgUserHasExistingUser={orgInvitesInfo.OrgUserHasExistingUserDict[orgUser.Id]}"
        };

        if (orgInvitesInfo.OrgSsoEnabled && orgInvitesInfo.OrgSsoLoginRequiredPolicyEnabled)
        {
            queryParams.Add($"orgSsoIdentifier={orgInvitesInfo.OrgSsoIdentifier}");
        }

        return $"{baseUrl}?{string.Join("&", queryParams)}";
    }

    private MailMessage CreateDefaultMessage(string subject, string toEmail)
    {
        return CreateDefaultMessage(subject, new List<string> { toEmail });
    }

    private static MailMessage CreateDefaultMessage(string subject, IEnumerable<string> toEmails)
    {
        return new MailMessage
        {
            ToEmails = toEmails,
            Subject = subject,
            MetaData = new Dictionary<string, object>()
        };
    }

    private async Task AddMessageContentAsync<T>(MailMessage message, string templateName, T model)
        where T : notnull
    {
        message.HtmlContent = await RenderAsync($"{templateName}.html", model);
        message.TextContent = await RenderAsync($"{templateName}.text", model);
    }

    /// <summary>
    /// Renders the most specific localized template for <paramref name="culture"/>
    /// (e.g. "{templateName}.es-ES.html", then "{templateName}.es.html"), falling back to the default template.
    /// HTML and text parts fall back independently.
    /// </summary>
    private async Task AddMessageContentAsync<T>(MailMessage message, string templateName, T model, string? culture)
        where T : notnull
    {
        message.HtmlContent = await RenderLocalizedAsync(templateName, "html", model, culture);
        message.TextContent = await RenderLocalizedAsync(templateName, "text", model, culture);
    }

    private async Task<string?> RenderLocalizedAsync<T>(string templateName, string type, T model, string? culture)
        where T : notnull
    {
        foreach (var candidate in MailCulture.GetCandidates(culture))
        {
            var localized = await RenderAsync($"{templateName}.{candidate}.{type}", model);
            if (localized != null)
            {
                return localized;
            }
        }

        return await RenderAsync($"{templateName}.{type}", model);
    }

    private async Task<string?> RenderAsync<T>(string templateName, T model)
        where T : notnull
    {
        await RegisterHelpersAndPartialsAsync();
        if (!_templateCache.TryGetValue(templateName, out var template))
        {
            var source = await ReadSourceAsync(templateName);
            if (source != null)
            {
                template = Handlebars.Compile(source);
                _templateCache.Add(templateName, template);
            }
        }
        return template != null ? template(model) : null;
    }

    private async Task<string?> ReadSourceAsync(string templateName)
    {
        var diskSource = await ReadSourceFromDiskAsync(templateName);
        if (!string.IsNullOrWhiteSpace(diskSource))
        {
            return diskSource;
        }

        var assembly = typeof(HandlebarsMailService).GetTypeInfo().Assembly;
        var fullTemplateName = $"{Namespace}.{templateName}.hbs";
        if (!assembly.GetManifestResourceNames().Any(f => f == fullTemplateName))
        {
            return null;
        }
        using (var s = assembly.GetManifestResourceStream(fullTemplateName)!)
        using (var sr = new StreamReader(s))
        {
            return await sr.ReadToEndAsync();
        }
    }

    private async Task<string?> ReadSourceFromDiskAsync(string templateName)
    {
        if (!_globalSettings.SelfHosted)
        {
            return null;
        }
        try
        {
            var templateFileSuffix = ".html";
            if (templateName.EndsWith(".txt"))
            {
                templateFileSuffix = ".txt";
            }
            else if (!templateName.EndsWith(".html"))
            {
                // unexpected suffix
                return null;
            }
            var suffixPosition = templateName.LastIndexOf(templateFileSuffix);
            var templateNameNoSuffix = templateName.Substring(0, suffixPosition);
            var templatePathNoSuffix = templateNameNoSuffix.Replace(".", "/");
            var diskPath = $"{_globalSettings.MailTemplateDirectory}/{templatePathNoSuffix}{templateFileSuffix}.hbs";
            var directory = Path.GetDirectoryName(diskPath);
            if (Directory.Exists(directory) && File.Exists(diskPath))
            {
                var fileContents = await File.ReadAllTextAsync(diskPath);
                return fileContents;
            }
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Failed to read mail template from disk.");
        }
        return null;
    }

    private async Task RegisterHelpersAndPartialsAsync()
    {
        if (_registeredHelpersAndPartials)
        {
            return;
        }
        _registeredHelpersAndPartials = true;

        var basicHtmlLayoutSource = await ReadSourceAsync("Layouts.Basic.html");
        Handlebars.RegisterTemplate("BasicHtmlLayout", basicHtmlLayoutSource);
        var basicTextLayoutSource = await ReadSourceAsync("Layouts.Basic.text");
        Handlebars.RegisterTemplate("BasicTextLayout", basicTextLayoutSource);
        var fullHtmlLayoutSource = await ReadSourceAsync("Layouts.Full.html");
        Handlebars.RegisterTemplate("FullHtmlLayout", fullHtmlLayoutSource);
        var fullTextLayoutSource = await ReadSourceAsync("Layouts.Full.text");
        Handlebars.RegisterTemplate("FullTextLayout", fullTextLayoutSource);
        var fullTextLayoutEsSource = await ReadSourceAsync("Layouts.Full.es.text");
        Handlebars.RegisterTemplate("FullTextLayoutEs", fullTextLayoutEsSource);
        var fullUpdatedHtmlLayoutSource = await ReadSourceAsync("Layouts.FullUpdated.html");
        Handlebars.RegisterTemplate("FullUpdatedHtmlLayout", fullUpdatedHtmlLayoutSource);
        var fullUpdatedTextLayoutSource = await ReadSourceAsync("Layouts.FullUpdated.text");
        Handlebars.RegisterTemplate("FullUpdatedTextLayout", fullUpdatedTextLayoutSource);
        var titleContactUsHtmlLayoutSource = await ReadSourceAsync("Layouts.TitleContactUs.html");
        Handlebars.RegisterTemplate("TitleContactUsHtmlLayout", titleContactUsHtmlLayoutSource);
        var titleContactUsTextLayoutSource = await ReadSourceAsync("Layouts.TitleContactUs.text");
        Handlebars.RegisterTemplate("TitleContactUsTextLayout", titleContactUsTextLayoutSource);
        var titleContactUsTextLayoutEsSource = await ReadSourceAsync("Layouts.TitleContactUs.es.text");
        Handlebars.RegisterTemplate("TitleContactUsTextLayoutEs", titleContactUsTextLayoutEsSource);
        var securityTasksHtmlLayoutSource = await ReadSourceAsync("Layouts.SecurityTasks.html");
        Handlebars.RegisterTemplate("SecurityTasksHtmlLayout", securityTasksHtmlLayoutSource);
        var securityTasksTextLayoutSource = await ReadSourceAsync("Layouts.SecurityTasks.text");
        Handlebars.RegisterTemplate("SecurityTasksTextLayout", securityTasksTextLayoutSource);
        var providerFullHtmlLayoutSource = await ReadSourceAsync("Layouts.ProviderFull.html");
        Handlebars.RegisterTemplate("ProviderFull", providerFullHtmlLayoutSource);

        Handlebars.RegisterHelper("date", (writer, context, parameters) =>
        {
            if (parameters.Length == 0 || !(parameters[0] is DateTime))
            {
                writer.WriteSafeString(string.Empty);
                return;
            }
            if (parameters.Length > 0 && parameters[1] is string)
            {
                writer.WriteSafeString(((DateTime)parameters[0]).ToString(parameters[1].ToString()));
            }
            else
            {
                writer.WriteSafeString(((DateTime)parameters[0]).ToString());
            }
        });

        Handlebars.RegisterHelper("usd", (writer, context, parameters) =>
        {
            if (parameters.Length == 0 || !(parameters[0] is decimal))
            {
                writer.WriteSafeString(string.Empty);
                return;
            }
            writer.WriteSafeString(((decimal)parameters[0]).ToString("C"));
        });

        Handlebars.RegisterHelper("link", (writer, context, parameters) =>
        {
            if (parameters.Length == 0)
            {
                writer.WriteSafeString(string.Empty);
                return;
            }

            var text = parameters[0].ToString();
            var href = text;
            var clickTrackingOff = false;
            if (parameters.Length == 2)
            {
                if (parameters[1] is string)
                {
                    var p1 = parameters[1].ToString();
                    if (p1 == "true" || p1 == "false")
                    {
                        clickTrackingOff = p1 == "true";
                    }
                    else
                    {
                        href = p1;
                    }
                }
                else if (parameters[1] is bool)
                {
                    clickTrackingOff = (bool)parameters[1];
                }
            }
            else if (parameters.Length > 2)
            {
                if (parameters[1] is string)
                {
                    href = parameters[1].ToString();
                }
                if (parameters[2] is string)
                {
                    var p2 = parameters[2].ToString();
                    if (p2 == "true" || p2 == "false")
                    {
                        clickTrackingOff = p2 == "true";
                    }
                }
                else if (parameters[2] is bool)
                {
                    clickTrackingOff = (bool)parameters[2];
                }
            }

            var clickTrackingText = (clickTrackingOff ? "clicktracking=off" : string.Empty);
            writer.WriteSafeString($"<a href=\"{href}\" target=\"_blank\" {clickTrackingText}>{text}</a>");
        });

        // Construct markup for admin and owner email addresses.
        // Using conditionals within the handlebar syntax was including extra spaces around
        // concatenated strings, which this helper avoids.
        Handlebars.RegisterHelper("formatAdminOwnerEmails", (writer, context, parameters) =>
        {
            if (parameters.Length == 0)
            {
                writer.WriteSafeString(string.Empty);
                return;
            }

            var emailList = new List<string>();
            if (parameters[0] is JsonElement jsonElement && jsonElement.ValueKind == JsonValueKind.Array)
            {
                emailList = jsonElement.EnumerateArray().Select(e => e.GetString()!).ToList();
            }
            else if (parameters[0] is IEnumerable<string> emails)
            {
                emailList = emails.ToList();
            }
            else
            {
                writer.WriteSafeString(string.Empty);
                return;
            }

            if (emailList.Count == 0)
            {
                writer.WriteSafeString(string.Empty);
                return;
            }

            string constructAnchorElement(string email)
            {
                return $"<a style=\"color: #175DDC\" href=\"mailto:{email}\">{email}</a>";
            }

            var outputMessage = "This request was initiated by ";

            if (emailList.Count == 1)
            {
                outputMessage += $"{constructAnchorElement(emailList[0])}.";
            }
            else
            {
                outputMessage += string.Join(", ", emailList.Take(emailList.Count - 1)
                    .Select(email => constructAnchorElement(email)));
                outputMessage += $" and {constructAnchorElement(emailList.Last())}.";
            }

            writer.WriteSafeString($"{outputMessage}");
        });

        // Returns the singular or plural form of a word based on the provided numeric value.
        Handlebars.RegisterHelper("plurality", (writer, context, parameters) =>
        {
            if (parameters.Length != 3)
            {
                writer.WriteSafeString(string.Empty);
                return;
            }

            if (int.TryParse(parameters[0].ToString(), out var number))
            {
                var singularText = parameters[1].ToString();
                var pluralText = parameters[2].ToString();
                writer.WriteSafeString(number == 1 ? singularText : pluralText);
            }
            else
            {
                writer.WriteSafeString(string.Empty);
            }
        });

        // Equality comparison helper for conditional templates.
        Handlebars.RegisterHelper("eq", (context, arguments) =>
        {
            if (arguments.Length != 2)
            {
                return false;
            }

            var value1 = arguments[0]?.ToString();
            var value2 = arguments[1]?.ToString();
            return string.Equals(value1, value2, StringComparison.OrdinalIgnoreCase);
        });
    }

    public async Task SendEmergencyAccessInviteEmailAsync(EmergencyAccess emergencyAccess, string name, string token)
    {
        if (string.IsNullOrEmpty(emergencyAccess.Email))
        {
            throw new BadRequestException("Emergency Access not valid.");
        }

        var message = CreateDefaultMessage($"Emergency Access Contact Invite", emergencyAccess.Email);
        var sanitizedName = CoreHelpers.SanitizeForEmail(name);
        var model = new EmergencyAccessInvitedViewModel
        {
            Name = sanitizedName,
            NameUrlEncoded = WebUtility.UrlEncode(sanitizedName),
            Email = WebUtility.UrlEncode(emergencyAccess.Email),
            Id = emergencyAccess.Id.ToString(),
            Token = WebUtility.UrlEncode(token),
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName
        };
        await AddMessageContentAsync(message, "Auth.EmergencyAccessInvited", model);
        message.Category = "EmergencyAccessInvited";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendEmergencyAccessAcceptedEmailAsync(string granteeEmail, string email)
    {
        var message = CreateDefaultMessage($"Accepted Emergency Access", email);
        var model = new EmergencyAccessAcceptedViewModel
        {
            GranteeEmail = granteeEmail,
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName
        };
        await AddMessageContentAsync(message, "Auth.EmergencyAccessAccepted", model);
        message.Category = "EmergencyAccessAccepted";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendEmergencyAccessConfirmedEmailAsync(string grantorName, string email)
    {
        var message = CreateDefaultMessage($"You Have Been Confirmed as Emergency Access Contact", email);
        var model = new EmergencyAccessConfirmedViewModel
        {
            Name = CoreHelpers.SanitizeForEmail(grantorName),
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName
        };
        await AddMessageContentAsync(message, "Auth.EmergencyAccessConfirmed", model);
        message.Category = "EmergencyAccessConfirmed";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendEmergencyAccessRecoveryInitiated(EmergencyAccess emergencyAccess, string initiatingName, string email)
    {
        var message = CreateDefaultMessage("Emergency Access Initiated", email);

        var remainingTime = DateTime.UtcNow - emergencyAccess.RecoveryInitiatedDate.GetValueOrDefault();

        var model = new EmergencyAccessRecoveryViewModel
        {
            Name = CoreHelpers.SanitizeForEmail(initiatingName),
            Action = emergencyAccess.Type.ToString(),
            DaysLeft = emergencyAccess.WaitTimeDays - Convert.ToInt32((remainingTime).TotalDays),
        };
        await AddMessageContentAsync(message, "Auth.EmergencyAccessRecovery", model);
        message.Category = "EmergencyAccessRecovery";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendEmergencyAccessRecoveryApproved(EmergencyAccess emergencyAccess, string approvingName, string email)
    {
        var message = CreateDefaultMessage("Emergency Access Approved", email);
        var model = new EmergencyAccessApprovedViewModel
        {
            Name = CoreHelpers.SanitizeForEmail(approvingName),
        };
        await AddMessageContentAsync(message, "Auth.EmergencyAccessApproved", model);
        message.Category = "EmergencyAccessApproved";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendEmergencyAccessRecoveryRejected(EmergencyAccess emergencyAccess, string rejectingName, string email)
    {
        var message = CreateDefaultMessage("Emergency Access Rejected", email);
        var model = new EmergencyAccessRejectedViewModel
        {
            Name = CoreHelpers.SanitizeForEmail(rejectingName),
        };
        await AddMessageContentAsync(message, "Auth.EmergencyAccessRejected", model);
        message.Category = "EmergencyAccessRejected";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendEmergencyAccessRecoveryReminder(EmergencyAccess emergencyAccess, string initiatingName, string email)
    {
        var message = CreateDefaultMessage("Pending Emergency Access Request", email);

        var remainingTime = DateTime.UtcNow - emergencyAccess.RecoveryInitiatedDate.GetValueOrDefault();

        var model = new EmergencyAccessRecoveryViewModel
        {
            Name = CoreHelpers.SanitizeForEmail(initiatingName),
            Action = emergencyAccess.Type.ToString(),
            DaysLeft = emergencyAccess.WaitTimeDays - Convert.ToInt32((remainingTime).TotalDays),
        };
        await AddMessageContentAsync(message, "Auth.EmergencyAccessRecoveryReminder", model);
        message.Category = "EmergencyAccessRecoveryReminder";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendEmergencyAccessRecoveryTimedOut(EmergencyAccess emergencyAccess, string initiatingName, string email)
    {
        var message = CreateDefaultMessage("Emergency Access Granted", email);
        var model = new EmergencyAccessRecoveryTimedOutViewModel
        {
            Name = CoreHelpers.SanitizeForEmail(initiatingName),
            Action = emergencyAccess.Type.ToString(),
        };
        await AddMessageContentAsync(message, "Auth.EmergencyAccessRecoveryTimedOut", model);
        message.Category = "EmergencyAccessRecoveryTimedOut";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendProviderSetupInviteEmailAsync(Provider provider, string token, string email)
    {
        var message = CreateDefaultMessage($"Create a Provider", email);
        var model = new ProviderSetupInviteViewModel
        {
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName,
            ProviderId = provider.Id.ToString(),
            Email = WebUtility.UrlEncode(email),
            Token = WebUtility.UrlEncode(token),
        };
        await AddMessageContentAsync(message, "Provider.ProviderSetupInvite", model);
        message.Category = "ProviderSetupInvite";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendBusinessUnitConversionInviteAsync(Organization organization, string token, string email)
    {
        var message = CreateDefaultMessage("Set Up Business Unit", email);
        var model = new BusinessUnitConversionInviteModel
        {
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName,
            OrganizationId = organization.Id.ToString(),
            Email = WebUtility.UrlEncode(email),
            Token = WebUtility.UrlEncode(token)
        };
        await AddMessageContentAsync(message, "Billing.BusinessUnitConversionInvite", model);
        message.Category = "BusinessUnitConversionInvite";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendProviderInviteEmailAsync(string providerName, ProviderUser providerUser, string token, string email)
    {
        var message = CreateDefaultMessage($"Join {providerName}", email);
        var model = new ProviderUserInvitedViewModel
        {
            ProviderName = CoreHelpers.SanitizeForEmail(providerName),
            Email = WebUtility.UrlEncode(providerUser.Email),
            ProviderId = providerUser.ProviderId.ToString(),
            ProviderUserId = providerUser.Id.ToString(),
            ProviderNameUrlEncoded = WebUtility.UrlEncode(providerName),
            Token = WebUtility.UrlEncode(token),
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName,
        };
        await AddMessageContentAsync(message, "Provider.ProviderUserInvited", model);
        message.Category = "ProviderSetupInvite";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendProviderConfirmedEmailAsync(string providerName, string email)
    {
        var message = CreateDefaultMessage($"You Have Been Confirmed To {providerName}", email);
        var model = new ProviderUserConfirmedViewModel
        {
            ProviderName = CoreHelpers.SanitizeForEmail(providerName),
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName
        };
        await AddMessageContentAsync(message, "Provider.ProviderUserConfirmed", model);
        message.Category = "ProviderUserConfirmed";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendProviderUserRemoved(string providerName, string email)
    {
        var message = CreateDefaultMessage($"You Have Been Removed from {providerName}", email);
        var model = new ProviderUserRemovedViewModel
        {
            ProviderName = CoreHelpers.SanitizeForEmail(providerName),
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName
        };
        await AddMessageContentAsync(message, "Provider.ProviderUserRemoved", model);
        message.Category = "ProviderUserRemoved";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendProviderUpdatePaymentMethod(
        Guid organizationId,
        string organizationName,
        string providerName,
        IEnumerable<string> emails)
    {
        var message = CreateDefaultMessage("Update your billing information", emails);

        var model = new ProviderUpdatePaymentMethodViewModel
        {
            OrganizationId = organizationId.ToString(),
            OrganizationName = CoreHelpers.PreventEmailAutoLinking(organizationName),
            ProviderName = CoreHelpers.PreventEmailAutoLinking(providerName),
            SiteName = _globalSettings.SiteName,
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash
        };

        await AddMessageContentAsync(message, "Provider.ProviderUpdatePaymentMethod", model);

        message.Category = "ProviderUpdatePaymentMethod";

        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendUpdatedTempPasswordEmailAsync(string email, string userName)
    {
        var message = CreateDefaultMessage("Master Password Has Been Changed", email);
        var model = new UpdateTempPasswordViewModel()
        {
            UserName = GetUserIdentifier(email, userName)
        };
        await AddMessageContentAsync(message, "UpdatedTempPassword", model);
        message.Category = "UpdatedTempPassword";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendFamiliesForEnterpriseOfferEmailAsync(string sponsorOrgName, string email, bool existingAccount, string token) =>
        await BulkSendFamiliesForEnterpriseOfferEmailAsync(sponsorOrgName, new[] { (email, existingAccount, token) });

    public async Task BulkSendFamiliesForEnterpriseOfferEmailAsync(string sponsorOrgName, IEnumerable<(string Email, bool ExistingAccount, string Token)> invites)
    {
        MailQueueMessage CreateMessage((string Email, bool ExistingAccount, string Token) invite)
        {
            var message = CreateDefaultMessage("Accept your Sponsored Families Plan", invite.Email);
            message.Category = "FamiliesForEnterpriseOffer";
            var model = new FamiliesForEnterpriseOfferViewModel
            {
                SponsorOrgName = CoreHelpers.PreventEmailAutoLinking(sponsorOrgName),
                SponsoredEmail = WebUtility.UrlEncode(invite.Email),
                ExistingAccount = invite.ExistingAccount,
                WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
                SiteName = _globalSettings.SiteName,
                SponsorshipToken = invite.Token,
            };
            var templateName = invite.ExistingAccount ?
                "FamiliesForEnterprise.FamiliesForEnterpriseOfferExistingAccount" :
                "FamiliesForEnterprise.FamiliesForEnterpriseOfferNewAccount";

            return new MailQueueMessage(message, templateName, model);
        }
        var messageModels = invites.Select(invite => CreateMessage(invite));
        await EnqueueMailAsync(messageModels);
    }

    public async Task SendFamiliesForEnterpriseRedeemedEmailsAsync(string familyUserEmail, string sponsorEmail)
    {
        // Email family user
        await SendFamiliesForEnterpriseInviteRedeemedToFamilyUserEmailAsync(familyUserEmail);

        // Email enterprise org user
        await SendFamiliesForEnterpriseInviteRedeemedToEnterpriseUserEmailAsync(sponsorEmail);
    }

    private async Task SendFamiliesForEnterpriseInviteRedeemedToFamilyUserEmailAsync(string email)
    {
        var message = CreateDefaultMessage("Success! Families Subscription Accepted", email);
        await AddMessageContentAsync(message, "FamiliesForEnterprise.FamiliesForEnterpriseRedeemedToFamilyUser", new BaseMailModel());
        message.Category = "FamilyForEnterpriseRedeemedToFamilyUser";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    private async Task SendFamiliesForEnterpriseInviteRedeemedToEnterpriseUserEmailAsync(string email)
    {
        var message = CreateDefaultMessage("Success! Families Subscription Accepted", email);
        await AddMessageContentAsync(message, "FamiliesForEnterprise.FamiliesForEnterpriseRedeemedToEnterpriseUser", new BaseMailModel());
        message.Category = "FamilyForEnterpriseRedeemedToEnterpriseUser";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendFamiliesForEnterpriseSponsorshipRevertingEmailAsync(string email, DateTime expirationDate)
    {
        var message = CreateDefaultMessage("Your Sponsored Families Plan will be ending", email);
        var model = new FamiliesForEnterpriseSponsorshipRevertingViewModel
        {
            ExpirationDate = expirationDate,
        };
        await AddMessageContentAsync(message, "FamiliesForEnterprise.FamiliesForEnterpriseSponsorshipReverting", model);
        message.Category = "FamiliesForEnterpriseSponsorshipReverting";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendOTPEmailAsync(string email, string token)
    {
        var message = CreateDefaultMessage("Your Bitwarden Verification Code", email);
        var model = new UserVerificationEmailTokenViewModel
        {
            Token = token,
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName,
        };
        await AddMessageContentAsync(message, "Auth.OTPEmail", model);
        message.MetaData.Add("SendGridBypassListManagement", true);
        message.Category = "OTP";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendUnclaimedOrganizationDomainEmailAsync(IEnumerable<string> adminEmails, string organizationId, string domainName)
    {
        var message = CreateDefaultMessage("Domain not claimed", adminEmails);
        var model = new OrganizationDomainUnverifiedViewModel
        {
            Url = $"{_globalSettings.BaseServiceUri.VaultWithHash}/organizations/{organizationId}/settings/domain-verification",
            DomainName = domainName
        };
        await AddMessageContentAsync(message, "OrganizationDomainUnclaimed", model);
        message.Category = "UnclaimedOrganizationDomain";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendSecretsManagerMaxSeatLimitReachedEmailAsync(Organization organization, int maxSeatCount,
        IEnumerable<string> ownerEmails)
    {
        var message = CreateDefaultMessage($"{organization.DisplayName()} Secrets Manager seat limit reached", ownerEmails);
        var model = new OrganizationSeatsMaxReachedViewModel
        {
            MaxSeatCount = maxSeatCount,
            VaultSubscriptionUrl = GetCloudVaultSubscriptionUrl(organization.Id),
            OrganizationName = CoreHelpers.PreventEmailAutoLinking(organization.DisplayName())
        };

        await AddMessageContentAsync(message, "OrganizationSmSeatsMaxReached", model);
        message.Category = "OrganizationSmSeatsMaxReached";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendSecretsManagerMaxServiceAccountLimitReachedEmailAsync(Organization organization, int maxSeatCount,
        IEnumerable<string> ownerEmails)
    {
        var message = CreateDefaultMessage($"{organization.DisplayName()} Secrets Manager machine accounts limit reached", ownerEmails);
        var model = new OrganizationServiceAccountsMaxReachedViewModel
        {
            MaxServiceAccountsCount = maxSeatCount,
            VaultSubscriptionUrl = GetCloudVaultSubscriptionUrl(organization.Id),
            OrganizationName = CoreHelpers.PreventEmailAutoLinking(organization.DisplayName())
        };

        await AddMessageContentAsync(message, "OrganizationSmServiceAccountsMaxReached", model);
        message.Category = "OrganizationSmServiceAccountsMaxReached";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendTrustedDeviceAdminApprovalEmailAsync(string email, DateTime utcNow, string ip,
        string deviceTypeDisplayName)
    {
        var message = CreateDefaultMessage("Login request approved", email);
        var model = new TrustedDeviceAdminApprovalViewModel
        {
            TheDate = utcNow.ToLongDateString(),
            TheTime = utcNow.ToShortTimeString(),
            TimeZone = _utcTimeZoneDisplay,
            IpAddress = ip,
            DeviceType = deviceTypeDisplayName,
        };
        await AddMessageContentAsync(message, "Auth.TrustedDeviceAdminApproval", model);
        message.Category = "TrustedDeviceAdminApproval";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendInitiateDeleteOrganzationEmailAsync(string email, Organization organization, string token)
    {
        var message = CreateDefaultMessage("Request to delete your organization", email);
        var model = new OrganizationInitiateDeleteModel
        {
            Token = WebUtility.UrlEncode(token),
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            SiteName = _globalSettings.SiteName,
            OrganizationId = organization.Id,
            OrganizationName = CoreHelpers.SanitizeForEmail(organization.DisplayName()),
            OrganizationNameUrlEncoded = WebUtility.UrlEncode(organization.Name),
            OrganizationBillingEmail = organization.BillingEmail,
            OrganizationPlan = organization.Plan,
            OrganizationSeats = organization.Seats.ToString(),
            OrganizationCreationDate = organization.CreationDate.ToLongDateString(),
            OrganizationCreationTime = organization.CreationDate.ToShortTimeString(),
            TimeZone = _utcTimeZoneDisplay,
        };
        await AddMessageContentAsync(message, "InitiateDeleteOrganzation", model);
        message.MetaData.Add("SendGridBypassListManagement", true);
        message.Category = "InitiateDeleteOrganzation";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendFamiliesForEnterpriseRemoveSponsorshipsEmailAsync(string email, string organizationId,
        string organizationName)
    {
        var message = CreateDefaultMessage("Your Sponsored Families Plan has been removed", email);
        var model = new FamiliesForEnterpriseRemoveOfferViewModel
        {
            SponsoredOrganizationId = organizationId,
            SponsoringOrgName = CoreHelpers.PreventEmailAutoLinking(organizationName),
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash
        };
        await AddMessageContentAsync(message, "FamiliesForEnterprise.FamiliesForEnterpriseRemovedFromFamilyUser", model);
        message.Category = "FamiliesForEnterpriseRemovedFromFamilyUser";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendDeviceApprovalRequestedNotificationEmailAsync(IEnumerable<string> adminEmails, Guid organizationId, string email, string? userName)
    {
        var templateName = _globalSettings.SelfHosted ?
            "AdminConsole.SelfHostNotifyAdminDeviceApprovalRequested" :
            "AdminConsole.NotifyAdminDeviceApprovalRequested";
        var message = CreateDefaultMessage("Review SSO login request for new device", adminEmails);
        var model = new DeviceApprovalRequestedViewModel
        {
            WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            UserNameRequestingAccess = GetUserIdentifier(email, userName),
            OrganizationId = organizationId,
        };
        await AddMessageContentAsync(message, templateName, model);
        message.Category = "DeviceApprovalRequested";
        await _mailDeliveryService.SendEmailAsync(message);
    }

    public async Task SendBulkSecurityTaskNotificationsAsync(Organization org, IEnumerable<UserSecurityTasksCount> securityTaskNotifications, IEnumerable<string> adminOwnerEmails)
    {
        MailQueueMessage CreateMessage(UserSecurityTasksCount notification)
        {
            var sanitizedOrgName = CoreHelpers.SanitizeForEmail(org.DisplayName());
            var message = CreateDefaultMessage($"{notification.TaskCount} at-risk password{(notification.TaskCount.Equals(1) ? "" : "s")} identified", notification.Email);
            var model = new SecurityTaskNotificationViewModel
            {
                OrgName = sanitizedOrgName,
                TaskCount = notification.TaskCount,
                AdminOwnerEmails = adminOwnerEmails.ToList(),
                WebVaultUrl = _globalSettings.BaseServiceUri.VaultWithHash,
            };
            message.Category = "SecurityTasksNotification";
            return new MailQueueMessage(message, "SecurityTasksNotification", model);
        }
        var messageModels = securityTaskNotifications.Select(CreateMessage);
        await EnqueueMailAsync(messageModels.ToList());
    }

    private static string GetUserIdentifier(string email, string? userName)
    {
        return string.IsNullOrEmpty(userName) ? email : CoreHelpers.SanitizeForEmail(userName);
    }

    public string GetCloudVaultSubscriptionUrl(Guid organizationId)
    {
        var region = Enum.TryParse<CloudRegion>(_globalSettings.BaseServiceUri.CloudRegion, ignoreCase: true, out var parsed)
            ? parsed
            : CloudRegion.US;
        var regionConfig = CloudRegionConfig.FindByRegion(region);
        return $"{regionConfig.VaultUrl}/#/organizations/{organizationId}/billing/subscription";
    }
}
