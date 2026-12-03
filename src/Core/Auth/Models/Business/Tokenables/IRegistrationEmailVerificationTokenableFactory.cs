using Bit.Core.Auth.Enums;

namespace Bit.Core.Auth.Models.Business.Tokenables;

public interface IRegistrationEmailVerificationTokenableFactory
{
    /// <summary>
    /// Mints a registration email verification token.
    /// </summary>
    /// <param name="email">The email address being registered.</param>
    /// <param name="name">The optional display name supplied at signup.</param>
    /// <param name="receiveMarketingEmails">Whether the user opted in to marketing emails.</param>
    /// <param name="emailSent">
    /// True when the token is delivered by email, so presenting it proves ownership of <paramref name="email"/>.
    /// </param>
    /// <param name="registrationSource">Where the registration started.</param>
    RegistrationEmailVerificationTokenable CreateToken(
        string email,
        string? name,
        bool receiveMarketingEmails,
        bool emailSent,
        RegistrationSource registrationSource);
}
