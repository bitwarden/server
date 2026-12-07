namespace Bit.Core.Platform.Mail.Delivery;

/// <summary>
/// Thrown when the mail provider did not accept a message after all send attempts.
/// </summary>
public class MailDeliveryException : Exception
{
    /// <param name="message">Callers log this message. Do not include sensitive data.</param>
    /// <param name="innerException">The exception from the last send attempt.</param>
    public MailDeliveryException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
