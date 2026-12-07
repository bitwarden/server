using System.Text;
using Bit.Core;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models.Api.Request.Accounts;
using Bit.Core.Auth.Models.Api.Response.Accounts;
using Bit.Core.Auth.Models.Business.Tokenables;
using Bit.Core.Auth.UserFeatures.Registration;
using Bit.Core.Auth.UserFeatures.WebAuthnLogin;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.KeyManagement.Kdf;
using Bit.Core.Models.Data;
using Bit.Core.Repositories;
using Bit.Core.Settings;
using Bit.Core.Tokens;
using Bit.Core.Utilities;
using Bit.Identity.Models.Request.Accounts;
using Bit.Identity.Models.Response.Accounts;
using Bit.SharedWeb.Utilities;
using Bitwarden.Server.Sdk.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace Bit.Identity.Controllers;

[Route("accounts")]
[ExceptionHandlerFilter]
public class AccountsController : Controller
{
    private readonly IUserRepository _userRepository;
    private readonly IRegisterUserCommand _registerUserCommand;
    private readonly IDataProtectorTokenFactory<WebAuthnLoginAssertionOptionsTokenable> _assertionOptionsDataProtector;
    private readonly IGetWebAuthnLoginCredentialAssertionOptionsCommand _getWebAuthnLoginCredentialAssertionOptionsCommand;
    private readonly ISendVerificationEmailForRegistrationCommand _sendVerificationEmailForRegistrationCommand;
    private readonly IDataProtectorTokenFactory<RegistrationEmailVerificationTokenable> _registrationEmailVerificationTokenDataFactory;
    private readonly IFeatureService _featureService;

    private readonly byte[]? _defaultKdfHmacKey = null;
    internal static readonly List<UserKdfInformation> _defaultKdfResults =
    [
        // The first result (index 0) should always return the "normal" default.
        new()
        {
            Kdf = KdfType.PBKDF2_SHA256,
            KdfIterations = KdfConstants.PBKDF2_ITERATIONS.Default,
        },
        // We want more weight for this default, so add it again
        new()
        {
            Kdf = KdfType.PBKDF2_SHA256,
            KdfIterations = KdfConstants.PBKDF2_ITERATIONS.Default,
        },
        // Add some other possible defaults...
        new()
        {
            Kdf = KdfType.PBKDF2_SHA256,
            KdfIterations = 100_000,
        },
        new()
        {
            Kdf = KdfType.PBKDF2_SHA256,
            KdfIterations = 5_000,
        },
        new()
        {
            Kdf = KdfType.Argon2id,
            KdfIterations = 3,
            KdfMemory = 64,
            KdfParallelism = 4,
        },
        // Mobile-friendly Argon2id default, tuned for iOS memory constraints.
        new()
        {
            Kdf = KdfType.Argon2id,
            KdfIterations = KdfConstants.ARGON2_ITERATIONS.Default,
            KdfMemory = KdfConstants.ARGON2_MEMORY.Default,
            KdfParallelism = KdfConstants.ARGON2_PARALLELISM.Default,
        }
    ];

    public AccountsController(
        IUserRepository userRepository,
        IRegisterUserCommand registerUserCommand,
        IDataProtectorTokenFactory<WebAuthnLoginAssertionOptionsTokenable> assertionOptionsDataProtector,
        IGetWebAuthnLoginCredentialAssertionOptionsCommand getWebAuthnLoginCredentialAssertionOptionsCommand,
        ISendVerificationEmailForRegistrationCommand sendVerificationEmailForRegistrationCommand,
        IDataProtectorTokenFactory<RegistrationEmailVerificationTokenable> registrationEmailVerificationTokenDataFactory,
        GlobalSettings globalSettings,
        IFeatureService featureService
        )
    {
        _userRepository = userRepository;
        _registerUserCommand = registerUserCommand;
        _assertionOptionsDataProtector = assertionOptionsDataProtector;
        _getWebAuthnLoginCredentialAssertionOptionsCommand = getWebAuthnLoginCredentialAssertionOptionsCommand;
        _sendVerificationEmailForRegistrationCommand = sendVerificationEmailForRegistrationCommand;
        _registrationEmailVerificationTokenDataFactory = registrationEmailVerificationTokenDataFactory;
        _featureService = featureService;

        if (CoreHelpers.SettingHasValue(globalSettings.KdfDefaultHashKey))
        {
            _defaultKdfHmacKey = Encoding.UTF8.GetBytes(globalSettings.KdfDefaultHashKey);
        }
    }

    [HttpPost("register/send-verification-email")]
    public async Task<IActionResult> PostRegisterSendVerificationEmail([FromBody] RegisterSendVerificationEmailRequestModel model)
    {
        var token = await _sendVerificationEmailForRegistrationCommand.Run(model.Email, model.Name,
            model.ReceiveMarketingEmails, model.FromMarketing, model.OpenOrgInvite, ResolveRequestCulture(model.Culture));

        if (token != null)
        {
            return Ok(token);
        }

        return NoContent();
    }

    [HttpPost("register/verification-email-clicked")]
    public async Task<IActionResult> PostRegisterVerificationEmailClicked([FromBody] RegisterVerificationEmailClickedRequestModel model)
    {
        var tokenValid = RegistrationEmailVerificationTokenable.ValidateToken(_registrationEmailVerificationTokenDataFactory, model.EmailVerificationToken, model.Email);

        // Check to see if the user already exists - this is just to catch the unlikely but possible case
        // where a user finishes registration and then clicks the email verification link again.
        var user = await _userRepository.GetByEmailAsync(model.Email);
        var userExists = user != null;

        if (!tokenValid || userExists)
        {
            throw new BadRequestException("Expired link. Please restart registration or try logging in. You may already have an account");
        }

        return Ok();
    }

    [HttpPost("register/finish")]
    public async Task<RegisterFinishResponseModel> PostRegisterFinish([FromBody] RegisterFinishRequestModel model)
    {
        var registerFinishData = model.ToData();
        var user = model.ToUser(registerFinishData.IsV2Encryption());
        SetCultureFromAcceptLanguage(user);

        // Users will either have an emailed token or an email verification token - not both.
        IdentityResult? identityResult = null;

        switch (model.GetTokenType())
        {
            case RegisterFinishTokenType.EmailVerification:
                identityResult = model.OpenOrgInvite is not null
                    ? await _registerUserCommand.RegisterUserViaEmailVerificationTokenAndOpenOrgInvite(
                        user,
                        registerFinishData,
                        model.EmailVerificationToken!,
                        model.OpenOrgInvite)
                    : await _registerUserCommand.RegisterUserViaEmailVerificationToken(
                        user,
                        registerFinishData,
                        model.EmailVerificationToken!);
                return ProcessRegistrationResult(identityResult, user);

            case RegisterFinishTokenType.OrganizationInvite:
                identityResult = await _registerUserCommand.RegisterUserViaOrganizationInviteToken(
                    user,
                    registerFinishData,
                    model.OrgInviteToken!,
                    model.OrganizationUserId);
                return ProcessRegistrationResult(identityResult, user);

            case RegisterFinishTokenType.OrgSponsoredFreeFamilyPlan:
                identityResult = await _registerUserCommand.RegisterUserViaOrganizationSponsoredFreeFamilyPlanInviteToken(
                    user,
                    registerFinishData,
                    model.OrgSponsoredFreeFamilyPlanToken!);
                return ProcessRegistrationResult(identityResult, user);

            case RegisterFinishTokenType.EmergencyAccessInvite:
                identityResult = await _registerUserCommand.RegisterUserViaAcceptEmergencyAccessInviteToken(
                    user,
                    registerFinishData,
                    model.AcceptEmergencyAccessInviteToken!,
                    (Guid)model.AcceptEmergencyAccessId!);
                return ProcessRegistrationResult(identityResult, user);

            case RegisterFinishTokenType.ProviderInvite:
                identityResult = await _registerUserCommand.RegisterUserViaProviderInviteToken(
                    user,
                    registerFinishData,
                    model.ProviderInviteToken!,
                    (Guid)model.ProviderUserId!);
                return ProcessRegistrationResult(identityResult, user);

            case RegisterFinishTokenType.SalesAssisted:
                identityResult = await _registerUserCommand.RegisterUserViaSalesAssistedToken(
                    user,
                    registerFinishData,
                    model.SalesAssistedToken!);
                return ProcessRegistrationResult(identityResult, user);

            default:
                throw new BadRequestException("Invalid registration finish request");
        }
    }

    private RegisterFinishResponseModel ProcessRegistrationResult(IdentityResult result, User user)
    {
        if (result.Succeeded)
        {
            return new RegisterFinishResponseModel();
        }

        foreach (var error in result.Errors.Where(e => e.Code != "DuplicateUserName"))
        {
            ModelState.AddModelError(string.Empty, error.Description);
        }

        throw new BadRequestException(ModelState);
    }

    /// <summary>
    /// New accounts have no language yet: use the browser's Accept-Language as a first guess so emails sent before
    /// the first login can already be localized. Clients replace it with the language selected in the app.
    /// </summary>
    private void SetCultureFromAcceptLanguage(User user)
    {
        var culture = ResolveRequestCulture(null);
        if (culture != null)
        {
            user.Culture = culture;
        }
    }

    /// <summary>
    /// Resolves the language for a not-yet-authenticated request: the culture the client sent (the language the
    /// app is displayed in) when supported, otherwise the first supported Accept-Language entry.
    /// Returns null when the localized emails feature is disabled or nothing is supported.
    /// </summary>
    private string? ResolveRequestCulture(string? clientCulture)
    {
        if (!_featureService.IsEnabled(FeatureFlagKeys.LocalizedMailerEmails))
        {
            return null;
        }

        if (SupportedUserCultures.TryNormalize(clientCulture, out var culture))
        {
            return culture;
        }

        var preferredLanguages = Request.GetTypedHeaders().AcceptLanguage
            .OrderByDescending(language => language.Quality ?? 1)
            .Select(language => language.Value.Value);

        return SupportedUserCultures.FirstSupported(preferredLanguages);
    }

    [HttpPost("prelogin")]
    [Obsolete("Migrating to use a more descriptive endpoint that would support different types of prelogins. " +
              "Use prelogin/password instead. This endpoint has no EOL at the time of writing.")]
    public async Task<PasswordPreloginResponseModel> PostPrelogin([FromBody] PasswordPreloginRequestModel model)
    {
        // Same as PostPasswordPrelogin to maintain compatibility. Do not make changes in this function body,
        // only make changes in MakePasswordPreloginCall
        return await MakePasswordPreloginCall(model);
    }

    // There are two functions done this way because the open api docs that get generated in our build pipeline
    // cannot handle two of the same post attributes on the same function call. That is why there is a
    // PostPrelogin and the more appropriate PostPasswordPrelogin.
    [HttpPost("prelogin/password")]
    public async Task<PasswordPreloginResponseModel> PostPasswordPrelogin([FromBody] PasswordPreloginRequestModel model)
    {
        // Same as PostPrelogin to maintain backwards compatibility. Do not make changes in this function body,
        // only make changes in MakePasswordPreloginCall
        return await MakePasswordPreloginCall(model);
    }

    private async Task<PasswordPreloginResponseModel> MakePasswordPreloginCall(PasswordPreloginRequestModel model)
    {
        var kdfInformation = await _userRepository.GetKdfInformationByEmailAsync(model.Email) ?? GetDefaultKdf(model.Email);
        return new PasswordPreloginResponseModel(kdfInformation, kdfInformation.MasterPasswordSalt);
    }

    [HttpGet("webauthn/assertion-options")]
    public WebAuthnLoginAssertionOptionsResponseModel GetWebAuthnLoginAssertionOptions()
    {
        var options = _getWebAuthnLoginCredentialAssertionOptionsCommand.GetWebAuthnLoginCredentialAssertionOptions();

        var tokenable = new WebAuthnLoginAssertionOptionsTokenable(WebAuthnLoginAssertionOptionsScope.Authentication, options);
        var token = _assertionOptionsDataProtector.Protect(tokenable);

        return new WebAuthnLoginAssertionOptionsResponseModel
        {
            Options = options,
            Token = token
        };
    }

    private UserKdfInformation GetDefaultKdf(string email)
    {
        // Always normalize email before use so casing differences in the request do not affect the response.
        var normalizedEmail = email.Trim().ToLowerInvariant();
        var kdfIndex = EnumerationProtectionHelpers.GetIndexForInputHash(_defaultKdfHmacKey, normalizedEmail, _defaultKdfResults.Count);
        // PM-31702: In the future we may need to generate a deterministic random salt, for the time being we will use email and null.
        var saltOptions = new string?[] { normalizedEmail, null };
        // we add the suffix ":salt" so the calculated index is independent of the kdfIndex calculation.
        var saltIndex = EnumerationProtectionHelpers.GetIndexForInputHash(_defaultKdfHmacKey, normalizedEmail + ":salt", saltOptions.Length);

        // deep copy to avoid thread issues with the static list
        var result = new UserKdfInformation()
        {
            Kdf = _defaultKdfResults[kdfIndex].Kdf,
            KdfIterations = _defaultKdfResults[kdfIndex].KdfIterations,
            KdfMemory = _defaultKdfResults[kdfIndex].KdfMemory,
            KdfParallelism = _defaultKdfResults[kdfIndex].KdfParallelism,
            MasterPasswordSalt = saltOptions[saltIndex]
        };

        return result;
    }
}
