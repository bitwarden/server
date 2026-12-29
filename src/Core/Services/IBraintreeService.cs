using Bit.Core.Billing.Subscriptions.Models;
using Braintree;

namespace Bit.Core.Services;

/// <summary>
/// The result of attempting to pay a Stripe invoice with Braintree.
/// </summary>
public enum BraintreePaymentOutcome
{
    /// <summary>The sale succeeded and the invoice was marked as paid.</summary>
    Paid,

    /// <summary>Braintree did not complete the sale, so the invoice is still open.</summary>
    Declined,

    /// <summary>No sale was attempted, for example because the invoice is already paid or has nothing due.</summary>
    NotEligible
}

public interface IBraintreeService
{
    Task<Customer?> GetCustomer(
        Stripe.Customer customer);

    /// <summary>
    /// Charges the invoice's amount due through Braintree and, if the sale succeeds, marks the invoice as paid.
    /// A declined sale is reported through the returned outcome and does not throw.
    /// </summary>
    /// <param name="subscriberId">The subscriber recorded on the Braintree transaction.</param>
    /// <param name="invoice">The Stripe invoice to pay, with <c>customer</c> expanded.</param>
    /// <param name="sendPaymentFailedEmail">
    /// Whether a declined sale may email the customer. Pass false when the caller reports the decline itself and
    /// collection will not be retried.
    /// </param>
    Task<BraintreePaymentOutcome> PayInvoice(
        SubscriberId subscriberId,
        Stripe.Invoice invoice,
        bool sendPaymentFailedEmail = true);
}
