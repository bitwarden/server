namespace Bit.Core.Enums;

public enum EventSystemUser : byte
{
    Unknown = 0,
    SCIM = 1,
    DomainVerification = 2,
    PublicApi = 3,
    TwoFactorDisabled = 4,
    BitwardenPortal = 5,

    /// <summary>PAM itself: an automatic access decision, or a background sweep acting on a lease.</summary>
    Pam = 6,

    /// <summary>A scheduled background job, such as the invite reminder job.</summary>
    ScheduledJob = 7,

    /// <summary>The billing service reacting to a payment provider webhook, such as a failed invoice payment.</summary>
    Billing = 8,
}
