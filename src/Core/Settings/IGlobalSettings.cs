using Bit.Core.Auth.Settings;

namespace Bit.Core.Settings;

public interface IGlobalSettings
{
    // This interface exists for testing. Add settings here as needed for testing
    [Obsolete(GlobalSettings.SelfHostedDeprecation, DiagnosticId = "BWP0002")]
    bool SelfHosted { get; set; }
    bool LiteDeployment { get; set; }
    string KnownProxies { get; set; }
    string KnownNetworks { get; set; }
    string ProjectName { get; set; }
    bool EnableCloudCommunication { get; set; }
    string LicenseDirectory { get; set; }
    string LicenseCertificatePassword { get; set; }
    string LicenseCertificatePath { get; set; }
    int OrganizationInviteExpirationHours { get; set; }
    int OrganizationInviteReminderBatchSize { get; set; }
    int OrganizationInviteReminderIntervalHours { get; set; }
    int EmergencyAccessInviteExpirationHours { get; set; }
    int ProviderInviteExpirationHours { get; set; }
    int TwoFactorUserVerificationTokenLifetimeInMinutes { get; set; }
    int TwoFactorRememberTokenLifetimeInDays { get; set; }
    int DeviceLastActivityCacheTtlHours { get; set; }
    bool DisableUserRegistration { get; set; }
    bool SuppressOnboardingInterstitials { get; set; }
    bool EnableEmailVerification { get; set; }
    bool EnableOpenInviteLinkEmailVerification { get; set; }
    bool EnableNewDeviceVerification { get; set; }
    IInstallationSettings Installation { get; set; }
    IFileStorageSettings Attachment { get; set; }
    IConnectionStringSettings Storage { get; set; }
    IBaseServiceUriSettings BaseServiceUri { get; set; }
    ISsoSettings Sso { get; set; }
    IPasswordlessAuthSettings PasswordlessAuth { get; set; }
    IDomainVerificationSettings DomainVerification { get; set; }
    ILaunchDarklySettings LaunchDarkly { get; set; }
    string DatabaseProvider { get; set; }
    GlobalSettings.SqlSettings SqlServer { get; set; }
    GlobalSettings.StripeSettings Stripe { get; set; }
    string DevelopmentDirectory { get; set; }
    IWebPushSettings WebPush { get; set; }
    GlobalSettings.EventLoggingSettings EventLogging { get; set; }
    GlobalSettings.WebAuthnSettings WebAuthn { get; set; }
    ICommunicationSettings Communication { get; set; }
}
