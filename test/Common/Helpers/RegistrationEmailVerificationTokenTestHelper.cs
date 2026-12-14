using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models.Business.Tokenables;
using Bit.Core.Settings;
using NSubstitute;

namespace Bit.Test.Common.Helpers;

/// <summary>
/// Mints registration email verification tokens for tests through the real factory, the only
/// supported mint path, so test tokens carry the same expiration and shape as production ones.
/// </summary>
public static class RegistrationEmailVerificationTokenTestHelper
{
    public static RegistrationEmailVerificationTokenable Create(
        string email,
        string? name = null,
        bool receiveMarketingEmails = false,
        bool emailSent = false,
        RegistrationSource registrationSource = RegistrationSource.Standard) =>
        new RegistrationEmailVerificationTokenableFactory(new GlobalSettings(), TimeProvider.System)
            .CreateToken(email, name, receiveMarketingEmails, emailSent, registrationSource);

    /// <summary>
    /// Makes a substituted factory mint real tokens, for tests of commands that take the factory as a
    /// dependency and then inspect the token they protect.
    /// </summary>
    public static void MintsRealTokens(this IRegistrationEmailVerificationTokenableFactory substituteFactory) =>
        substituteFactory
            .CreateToken(default!, default, default, default, default)
            .ReturnsForAnyArgs(callInfo => Create(
                callInfo.ArgAt<string>(0),
                callInfo.ArgAt<string?>(1),
                callInfo.ArgAt<bool>(2),
                callInfo.ArgAt<bool>(3),
                callInfo.ArgAt<RegistrationSource>(4)));
}
