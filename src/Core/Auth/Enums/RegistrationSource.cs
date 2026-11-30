namespace Bit.Core.Auth.Enums;

/// <summary>
/// Where an email-verified registration started. Recorded on the server when the
/// registration email verification token is minted, so it cannot be changed by the client.
/// </summary>
public enum RegistrationSource : byte
{
    /// <summary>
    /// Standard self-service signup.
    /// </summary>
    Standard = 0,

    /// <summary>
    /// Signup that arrived from the marketing site intending to buy Premium.
    /// </summary>
    PremiumIntent = 1,

    /// <summary>
    /// Signup that started from a paid-plan trial page (Families, Teams or Enterprise).
    /// </summary>
    PaidPlanTrial = 2,
}
