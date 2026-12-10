using AutoFixture.Xunit2;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models.Business.Tokenables;
using Bit.Core.Settings;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Bit.Core.Test.Auth.Models.Business.Tokenables;

public class RegistrationEmailVerificationTokenableFactoryTests
{
    private static readonly DateTime _now = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);

    private static RegistrationEmailVerificationTokenableFactory GetSut(int? lifetimeMinutes = null)
    {
        var globalSettings = new GlobalSettings();
        if (lifetimeMinutes.HasValue)
        {
            globalSettings.RegistrationEmailVerificationTokenLifetimeMinutes = lifetimeMinutes.Value;
        }

        var timeProvider = new FakeTimeProvider();
        timeProvider.SetUtcNow(_now);
        return new RegistrationEmailVerificationTokenableFactory(globalSettings, timeProvider);
    }

    [Theory]
    [InlineAutoData(RegistrationSource.Standard, true)]
    [InlineAutoData(RegistrationSource.PremiumIntent, true)]
    [InlineAutoData(RegistrationSource.PaidPlanTrial, false)]
    public void CreateToken_BindsAllProperties(RegistrationSource source, bool emailSent, string email, string name)
    {
        var token = GetSut().CreateToken(email, name, receiveMarketingEmails: true, emailSent, source);

        Assert.Equal(email, token.Email);
        Assert.Equal(name, token.Name);
        Assert.True(token.ReceiveMarketingEmails);
        Assert.Equal(emailSent, token.EmailSent);
        Assert.Equal(source, token.RegistrationSource);
        Assert.Equal(RegistrationEmailVerificationTokenable.TokenIdentifier, token.Identifier);
    }

    [Theory, AutoData]
    public void CreateToken_DefaultLifetime_ExpiresAfterFifteenMinutes(string email)
    {
        var token = GetSut().CreateToken(email, null, false, true, RegistrationSource.Standard);

        Assert.Equal(_now.AddMinutes(15), token.ExpirationDate);
    }

    [Theory, AutoData]
    public void CreateToken_ConfiguredLifetime_SetsExpirationFromGlobalSettings(string email)
    {
        var token = GetSut(lifetimeMinutes: 45).CreateToken(email, null, false, true, RegistrationSource.Standard);

        Assert.Equal(_now.AddMinutes(45), token.ExpirationDate);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void CreateToken_MissingEmail_Throws(string? email)
    {
        Assert.Throws<ArgumentNullException>(() =>
            GetSut().CreateToken(email!, null, false, true, RegistrationSource.Standard));
    }
}
