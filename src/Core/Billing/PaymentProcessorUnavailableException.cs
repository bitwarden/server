namespace Bit.Core.Billing;

/// <summary>
/// Thrown when an operation needs a payment processor and the deployment has none
/// (<see cref="Settings.BillingCapabilitySettings.HasPaymentProcessor"/> is <see langword="false"/>).
/// Code that throws this logs at Error level before throwing, so a later catch cannot hide the failure.
/// </summary>
/// <param name="message">Which operation needed a payment processor.</param>
public class PaymentProcessorUnavailableException(string message) : BillingException(message: message);
