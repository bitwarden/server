using Bit.Core.Auth.UserFeatures.EmergencyAccess.Commands;
using Bit.Core.Auth.UserFeatures.EmergencyAccess.Interfaces;
using Bit.Core.Auth.UserFeatures.Registration;
using Bit.Core.Auth.UserFeatures.Registration.Implementations;
using Bit.Core.Auth.UserFeatures.TdeOffboardingPassword.Interfaces;
using Bit.Core.Auth.UserFeatures.TempPassword;
using Bit.Core.Auth.UserFeatures.TempPassword.Interfaces;
using Bit.Core.Auth.UserFeatures.TwoFactorAuth;
using Bit.Core.Auth.UserFeatures.TwoFactorAuth.Implementations;
using Bit.Core.Auth.UserFeatures.TwoFactorAuth.Interfaces;
using Bit.Core.Auth.UserFeatures.UserApiKey;
using Bit.Core.Auth.UserFeatures.UserApiKey.Interfaces;
using Bit.Core.Auth.UserFeatures.UserEmail;
using Bit.Core.Auth.UserFeatures.UserMasterPassword;
using Bit.Core.Auth.UserFeatures.UserMasterPassword.Interfaces;
using Bit.Core.Auth.UserFeatures.UserVerification;
using Bit.Core.Auth.UserFeatures.WebAuthnCredentialReview;
using Bit.Core.Auth.UserFeatures.WebAuthnCredentialReview.Implementations;
using Bit.Core.Auth.UserFeatures.WebAuthnLogin;
using Bit.Core.Auth.UserFeatures.WebAuthnLogin.Implementations;
using Bit.Core.Billing.Premium.Services;
using Bit.Core.KeyManagement.UserKey;
using Bit.Core.KeyManagement.UserKey.Implementations;
using Bit.Core.Services;
using Bit.Core.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Bit.Core.Auth.UserFeatures;

public static class UserServiceCollectionExtensions
{
    public static void AddUserServices(this IServiceCollection services, IGlobalSettings globalSettings)
    {
        services.AddScoped<IUserService, UserService>();
        services.TryAddScoped<IMasterPasswordService, MasterPasswordService>();
        services.AddEmergencyAccessCommands();
        services.AddUserPasswordCommands();
        services.AddUserRegistrationCommands();
        services.AddWebAuthnLoginCommands();
        services.AddWebAuthnCredentialReviewQueries();
        services.AddTdeOffboardingPasswordCommands();
        services.AddTempPasswordCommands();
        services.AddTwoFactorCommandsQueries();
        services.AddUserApiKeyCommands();
        services.AddUserEmailCommands();
        services.AddUserVerificationCommands();
        services.AddSsoJitProvisionTrustedDeviceCommands();
    }

    private static void AddUserVerificationCommands(this IServiceCollection services)
    {
        services.AddScoped<IUserVerificationOtpCommand, UserVerificationOtpCommand>();
    }

    private static void AddSsoJitProvisionTrustedDeviceCommands(this IServiceCollection services)
    {
        services.TryAddScoped<DeviceTrust.IFinishSsoJitProvisionTrustedDeviceCommand,
            DeviceTrust.FinishSsoJitProvisionTrustedDeviceCommand>();
    }

    private static void AddUserEmailCommands(this IServiceCollection services)
    {
        services.AddScoped<IChangeEmailCommand, ChangeEmailCommand>();
        services.AddScoped<ISelfServiceChangeEmailCommand, SelfServiceChangeEmailCommand>();
    }

    private static void AddUserApiKeyCommands(this IServiceCollection services)
    {
        services.AddScoped<IRotateUserApiKeyCommand, RotateUserApiKeyCommand>();
    }

    private static void AddEmergencyAccessCommands(this IServiceCollection services)
    {
        services.AddScoped<IDeleteEmergencyAccessCommand, DeleteEmergencyAccessCommand>();
    }

    public static void AddUserKeyCommands(this IServiceCollection services, IGlobalSettings globalSettings)
    {
        services.AddScoped<IRotateUserAccountKeysCommand, RotateUserAccountKeysCommand>();
    }

    private static void AddUserPasswordCommands(this IServiceCollection services)
    {
        services.AddScoped<IFinishSsoJitProvisionMasterPasswordCommand, FinishSsoJitProvisionMasterPasswordCommand>();
        services.AddScoped<ISetInitialMasterPasswordCommandV1, SetInitialMasterPasswordCommandV1>();
        services.AddScoped<ITdeSetPasswordCommand, TdeSetPasswordCommand>();
        services.AddScoped<ISelfServicePasswordChangeCommand, SelfServicePasswordChangeCommand>();
    }

    private static void AddTdeOffboardingPasswordCommands(this IServiceCollection services)
    {
        services.AddScoped<ITdeOffboardingPasswordCommand, TdeOffboardingPasswordCommand>();
    }

    private static void AddTempPasswordCommands(this IServiceCollection services)
    {
        services.AddScoped<IReplaceAdminSetTemporaryPasswordCommand, ReplaceAdminSetTemporaryPasswordCommand>();
    }

    private static void AddUserRegistrationCommands(this IServiceCollection services)
    {
        services.AddScoped<ISendVerificationEmailForRegistrationCommand, SendVerificationEmailForRegistrationCommand>();
        services.AddScoped<IRegisterUserCommand, RegisterUserCommand>();
        // RegisterUserCommand depends on it, so it is registered wherever the command is.
        services.TryAddSingleton<ReversePremiumTrialEnrollmentMetrics>();
        services.TryAddScoped<IReversePremiumTrialEnrollment, ReversePremiumTrialEnrollment>();
    }

    private static void AddWebAuthnLoginCommands(this IServiceCollection services)
    {
        services.AddScoped<IGetWebAuthnLoginCredentialCreateOptionsCommand, GetWebAuthnLoginCredentialCreateOptionsCommand>();
        services.AddScoped<ICreateWebAuthnLoginCredentialCommand, CreateWebAuthnLoginCredentialCommand>();
        services.AddScoped<IGetWebAuthnLoginCredentialAssertionOptionsCommand, GetWebAuthnLoginCredentialAssertionOptionsCommand>();
        services.AddScoped<IAssertWebAuthnLoginCredentialCommand, AssertWebAuthnLoginCredentialCommand>();
        services.AddScoped<IWebAuthnChallengeCacheProvider, WebAuthnChallengeCacheProvider>();
    }

    private static void AddWebAuthnCredentialReviewQueries(this IServiceCollection services)
    {
        services.TryAddScoped<IGetWebAuthnCredentialReviewStatusQuery, GetWebAuthnCredentialReviewStatusQuery>();
    }

    private static void AddTwoFactorCommandsQueries(this IServiceCollection services)
    {
        services
            .AddScoped<ICompleteTwoFactorWebAuthnRegistrationCommand, CompleteTwoFactorWebAuthnRegistrationCommand>();
        services
            .AddScoped<IStartTwoFactorWebAuthnRegistrationCommand,
                StartTwoFactorWebAuthnRegistrationCommand>();
        services.AddScoped<IDeleteTwoFactorWebAuthnCredentialCommand, DeleteTwoFactorWebAuthnCredentialCommand>();
        services.AddScoped<ITwoFactorIsEnabledQuery, TwoFactorIsEnabledQuery>();
        services.AddScoped<IResetUserTwoFactorCommand, ResetUserTwoFactorCommand>();
        services.AddScoped<IIssueTwoFactorRememberTokenCommand, IssueTwoFactorRememberTokenCommand>();
        services.AddScoped<IValidateTwoFactorRememberTokenQuery, ValidateTwoFactorRememberTokenQuery>();
        services.AddScoped<IRevokeTwoFactorRememberTokensCommand, RevokeTwoFactorRememberTokensCommand>();
    }

}
