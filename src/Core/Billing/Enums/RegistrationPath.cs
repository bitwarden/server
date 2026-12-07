namespace Bit.Core.Billing.Enums;

/// <summary>
/// How a new account was registered. Used to decide whether the account is eligible for the
/// reverse Premium trial.
/// </summary>
public enum RegistrationPath
{
    /// <summary>
    /// A registration path that has not been classified. Never eligible.
    /// </summary>
    Other = 0,
    EmailVerification,
    EmailVerificationWithOpenOrganizationInvite,
    EmergencyAccessInvite,
    OrganizationInvite,
    SponsoredFamilies,
    ProviderInvite,
    SalesAssisted,
    SsoProvisioned,
}
