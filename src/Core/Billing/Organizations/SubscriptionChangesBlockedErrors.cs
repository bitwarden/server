using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.InviteUsers.Validation.PasswordManager;
using Bit.Core.AdminConsole.Utilities.Errors;

namespace Bit.Core.Billing.Organizations;

public static class SubscriptionChangesBlockedErrors
{
    public const string Message =
        "You cannot manage your subscription because an update has already been scheduled. To make further changes, contact support.";
}

public record PasswordManagerSubscriptionChangesBlockedError(PasswordManagerSubscriptionUpdate InvalidRequest)
    : Error<PasswordManagerSubscriptionUpdate>(Code, InvalidRequest)
{
    public const string Code = SubscriptionChangesBlockedErrors.Message;
}
