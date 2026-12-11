using Bit.Core.Auth.Enums;
using Bit.Core.Settings;

namespace Bit.Core.Auth.Models.Business.Tokenables;

public class RegistrationEmailVerificationTokenableFactory : IRegistrationEmailVerificationTokenableFactory
{
    private readonly GlobalSettings _globalSettings;
    private readonly TimeProvider _timeProvider;

    public RegistrationEmailVerificationTokenableFactory(GlobalSettings globalSettings, TimeProvider timeProvider)
    {
        _globalSettings = globalSettings;
        _timeProvider = timeProvider;
    }

    public RegistrationEmailVerificationTokenable CreateToken(
        string email,
        string? name,
        bool receiveMarketingEmails,
        bool emailSent,
        RegistrationSource registrationSource)
    {
        var token = new RegistrationEmailVerificationTokenable(
            email, name, receiveMarketingEmails, emailSent, registrationSource)
        {
            ExpirationDate = _timeProvider.GetUtcNow().UtcDateTime
                .AddMinutes(_globalSettings.RegistrationEmailVerificationTokenLifetimeMinutes)
        };
        return token;
    }
}
