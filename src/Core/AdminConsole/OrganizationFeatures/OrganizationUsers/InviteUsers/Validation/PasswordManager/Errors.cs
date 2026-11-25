using Bit.Core.AdminConsole.Utilities.Errors;
using Bit.Core.Billing.Subscriptions.Schedules;

namespace Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.InviteUsers.Validation.PasswordManager;

/// <summary>
/// The organization is at its seat cap and the member inviting can manage billing, so they can raise the cap
/// themselves.
/// </summary>
public record PasswordManagerSeatLimitHasBeenReachedError(PasswordManagerSubscriptionUpdate InvalidRequest)
    : Error<PasswordManagerSubscriptionUpdate>(GetErrorMessage(InvalidRequest), InvalidRequest)
{
    // Reported against the autoscale cap, not Seats: this error only comes from the MaxSeatsExceeded branch, and
    // the limit that was breached there is MaxAutoScaleSeats.
    private static string GetErrorMessage(PasswordManagerSubscriptionUpdate invalidRequest) =>
        string.Format(Code, invalidRequest.MaxAutoScaleSeats);

    public const string Code = "Seat limit of {0} has been reached. Increase your seat limit to invite more members.";
}

/// <summary>
/// The organization is at its seat cap and the member inviting cannot manage billing, so they have to go through
/// an owner to raise the cap.
/// </summary>
public record PasswordManagerSeatLimitHasBeenReachedNoBillingAccessError(PasswordManagerSubscriptionUpdate InvalidRequest)
    : Error<PasswordManagerSubscriptionUpdate>(GetErrorMessage(InvalidRequest), InvalidRequest)
{
    // Reported against the autoscale cap, not Seats: this error only comes from the MaxSeatsExceeded branch, and
    // the limit that was breached there is MaxAutoScaleSeats.
    private static string GetErrorMessage(PasswordManagerSubscriptionUpdate invalidRequest) =>
        string.Format(Code, invalidRequest.MaxAutoScaleSeats);

    public const string Code = "Seat limit of {0} has been reached. Contact your organization owner to increase the seat limit.";
}

public record PasswordManagerPlanDoesNotAllowAdditionalSeatsError(PasswordManagerSubscriptionUpdate InvalidRequest)
    : Error<PasswordManagerSubscriptionUpdate>(GetErrorMessage(InvalidRequest), InvalidRequest)
{
    private static string GetErrorMessage(PasswordManagerSubscriptionUpdate invalidRequest) =>
        string.Format(Code, invalidRequest.Seats);

    public const string Code = "Seat limit of {0} has been reached. Contact Customer Support to upgrade your plan.";
}

public record PasswordManagerPlanOnlyAllowsMaxAdditionalSeatsError(PasswordManagerSubscriptionUpdate InvalidRequest)
    : Error<PasswordManagerSubscriptionUpdate>(GetErrorMessage(InvalidRequest), InvalidRequest)
{
    private static string GetErrorMessage(PasswordManagerSubscriptionUpdate invalidRequest) =>
        string.Format(Code, invalidRequest.PasswordManagerPlan?.MaxAdditionalSeats);

    public const string Code = "Organization plan allows a maximum of {0} additional seats.";
}

public record PasswordManagerMustHaveSeatsError(PasswordManagerSubscriptionUpdate InvalidRequest)
    : Error<PasswordManagerSubscriptionUpdate>(Code, InvalidRequest)
{
    public const string Code = "You do not have any Password Manager seats!";
}

/// <summary>
/// Adding seats would change a subscription whose self-serve changes are blocked by a hand-made schedule.
/// </summary>
public record PasswordManagerSelfServeBlockedError(PasswordManagerSubscriptionUpdate InvalidRequest)
    : Error<PasswordManagerSubscriptionUpdate>(Code, InvalidRequest)
{
    public const string Code = SelfServeBlockedQuery.ErrorMessage;
}

/// <summary>
/// The subscription's schedule could not be read, so whether adding seats is blocked is unknown. The invite fails
/// closed rather than risk changing a subscription with a hand-made schedule.
/// </summary>
public record PasswordManagerSubscriptionLookupFailedError(PasswordManagerSubscriptionUpdate InvalidRequest)
    : Error<PasswordManagerSubscriptionUpdate>(Code, InvalidRequest)
{
    public const string Code = "We couldn't verify your subscription. Please try again.";
}
