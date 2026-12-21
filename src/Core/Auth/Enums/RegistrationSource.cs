namespace Bit.Core.Auth.Enums;

/// <summary>
/// Where an email-verified registration started. Recorded on the server when the
/// registration email verification token is minted, so it cannot be changed by the client.
/// </summary>
/// <remarks>
/// No member has the value 0, so an unset or defaulted value is not a known source.
/// </remarks>
public enum RegistrationSource : byte
{
    /// <summary>
    /// Standard self-service signup.
    /// </summary>
    Standard = 1,

    /// <summary>
    /// Signup that arrived from the marketing site intending to buy Premium.
    /// </summary>
    PremiumIntent = 2,

    /// <summary>
    /// Signup that started from a paid-plan trial page (Families, Teams or Enterprise).
    /// </summary>
    PaidPlanTrial = 3,
}
