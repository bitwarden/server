// FIXME: Update this file to be null safe and then delete the line below
#nullable disable

using System.Text.Json.Serialization;
using Bit.Core.Auth.Enums;
using Bit.Core.Tokens;

namespace Bit.Core.Auth.Models.Business.Tokenables;

// <summary>
// This token contains encrypted registration information for new users. The token is sent via email for verification as
// part of a link to complete the registration process.
// </summary>
public class RegistrationEmailVerificationTokenable : ExpiringTokenable
{
    public const string ClearTextPrefix = "BwRegistrationEmailVerificationToken_";
    public const string DataProtectorPurpose = "RegistrationEmailVerificationTokenDataProtector";
    public const string TokenIdentifier = "RegistrationEmailVerificationToken";

    // Binding properties use [JsonInclude] internal set so only the factory (in Bit.Core) can mint a token.
    // [JsonInclude] is required: JsonSerializer with default options ignores non-public setters, and
    // deserialized tokens would silently come back with default values.
    [JsonInclude]
    public string Identifier { get; internal set; } = TokenIdentifier;

    [JsonInclude]
    public string Name { get; internal set; }
    [JsonInclude]
    public string Email { get; internal set; }
    [JsonInclude]
    public bool ReceiveMarketingEmails { get; internal set; }

    /// <summary>
    /// True when this token was delivered by email, so presenting it proves ownership of <see cref="Email"/>.
    /// False when it was returned directly to the caller without an email being sent.
    /// Null for tokens issued before this property existed.
    /// </summary>
    // TODO: PM-45479 - Make this a non-nullable bool and drop the null case from the doc comment.
    [JsonInclude]
    public bool? EmailSent { get; internal set; }

    /// <summary>
    /// Where the registration started. Set on the server when the token is minted.
    /// Null for tokens issued before this property existed: treat null as unknown, never as
    /// <see cref="Enums.RegistrationSource.Standard"/>.
    /// </summary>
    [JsonInclude]
    public RegistrationSource? RegistrationSource { get; internal set; }

    [JsonConstructor]
    public RegistrationEmailVerificationTokenable()
    {
    }

    /// <summary>
    /// Mint through <see cref="IRegistrationEmailVerificationTokenableFactory"/>, which sets the expiration.
    /// </summary>
    internal RegistrationEmailVerificationTokenable(string email, string name, bool receiveMarketingEmails,
        bool emailSent, RegistrationSource registrationSource)
    {
        if (string.IsNullOrEmpty(email))
        {
            throw new ArgumentNullException(nameof(email));
        }

        Email = email;
        Name = name;
        ReceiveMarketingEmails = receiveMarketingEmails;
        EmailSent = emailSent;
        RegistrationSource = registrationSource;
    }

    public bool TokenIsValid(string email)
    {
        if (Email == default || email == default)
        {
            return false;
        }

        return Email.Equals(email, StringComparison.InvariantCultureIgnoreCase);
    }

    // Validates deserialized
    protected override bool TokenIsValid() =>
        Identifier == TokenIdentifier
        && !string.IsNullOrWhiteSpace(Email);


    public static bool ValidateToken(IDataProtectorTokenFactory<RegistrationEmailVerificationTokenable> dataProtectorTokenFactory, string token, string userEmail)
    {
        return dataProtectorTokenFactory.TryUnprotect(token, out var tokenable)
               && tokenable.Valid
               && tokenable.TokenIsValid(userEmail);
    }


}
