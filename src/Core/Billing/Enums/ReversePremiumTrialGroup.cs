namespace Bit.Core.Billing.Enums;

/// <summary>
/// The outcome of evaluating a new account for the reverse Premium trial. Decided once, when the
/// account is created. A <c>null</c> value on the user means the account was never evaluated.
/// </summary>
public enum ReversePremiumTrialGroup : byte
{
    /// <summary>
    /// The account was created through a registration path that does not qualify for the trial.
    /// </summary>
    Ineligible = 0,

    /// <summary>
    /// The account qualified but was held out: it gets the standard Free experience.
    /// </summary>
    Control = 1,

    /// <summary>
    /// The account qualified and was given the trial.
    /// </summary>
    Trial = 2,
}
