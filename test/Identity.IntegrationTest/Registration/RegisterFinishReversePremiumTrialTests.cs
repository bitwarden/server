using Bit.Core;
using Bit.Core.Auth.Models.Api.Request.Accounts;
using Bit.Core.Billing.Enums;
using Bit.Core.Enums;
using Bit.Core.KeyManagement.Kdf;
using Bit.IntegrationTestCommon.Factories;
using Bitwarden.Server.Sdk.Features;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace Bit.Identity.IntegrationTest.Registration;

/// <summary>
/// End-to-end checks that register-finish records the reverse Premium trial outcome on the new user.
/// </summary>
public class RegisterFinishReversePremiumTrialTests
{
    private static IdentityApplicationFactory CreateFactory(bool flagEnabled, int trialPercentage)
    {
        var factory = new IdentityApplicationFactory();
        factory.SubstituteService<IFeatureService>(featureService =>
        {
            featureService.IsEnabled(FeatureFlagKeys.PM35254_ReversePremiumTrial).Returns(flagEnabled);
            featureService
                .GetIntVariation(FeatureFlagKeys.PM35254_ReversePremiumTrialPercentage, Arg.Any<int>())
                .Returns(trialPercentage);
        });
        return factory;
    }

    private static async Task<Core.Entities.User> RegisterViaEmailVerificationAsync(
        IdentityApplicationFactory factory, string? fromMarketing = null)
    {
        var email = $"reverse-trial+{Guid.NewGuid()}@email.com";

        var sendContext = await factory.PostRegisterSendEmailVerificationAsync(
            new RegisterSendVerificationEmailRequestModel
            {
                Email = email,
                Name = "Reverse Trial",
                ReceiveMarketingEmails = false,
                FromMarketing = fromMarketing,
            });
        Assert.Equal(StatusCodes.Status204NoContent, sendContext.Response.StatusCode);

        var finishContext = await factory.PostRegisterFinishAsync(new RegisterFinishRequestModel
        {
            Email = email,
            MasterPasswordHash = "master_password_hash",
            EmailVerificationToken = factory.RegistrationTokens[email],
            Kdf = KdfType.PBKDF2_SHA256,
            KdfIterations = KdfConstants.PBKDF2_ITERATIONS.Default,
            UserSymmetricKey = "user_symmetric_key",
            UserAsymmetricKeys = new KeysRequestModel
            {
                PublicKey = "public_key",
                EncryptedPrivateKey = "encrypted_private_key",
            },
        });
        Assert.Equal(StatusCodes.Status200OK, finishContext.Response.StatusCode);

        return await factory.GetDatabaseContext().Users.AsNoTracking().SingleAsync(u => u.Email == email);
    }

    [Fact]
    public async Task StandardSignup_WhenEveryEligibleAccountGetsTheTrial_IsSavedInTrialGroupWithoutPremiumOrGateway()
    {
        var factory = CreateFactory(flagEnabled: true, trialPercentage: 100);

        var user = await RegisterViaEmailVerificationAsync(factory);

        Assert.Equal(ReversePremiumTrialGroup.Trial, user.ReversePremiumTrialGroup);
        Assert.NotNull(user.ReversePremiumTrialEndDate);
        Assert.Equal(user.CreationDate.AddDays(30), user.ReversePremiumTrialEndDate.Value, TimeSpan.FromSeconds(1));
        // No paid Premium and no billing provider record is created for a trial user.
        Assert.False(user.Premium);
        Assert.Null(user.Gateway);
        Assert.Null(user.GatewayCustomerId);
        Assert.Null(user.GatewaySubscriptionId);
    }

    [Fact]
    public async Task StandardSignup_WhenNoEligibleAccountGetsTheTrial_IsSavedInControlGroup()
    {
        var factory = CreateFactory(flagEnabled: true, trialPercentage: 0);

        var user = await RegisterViaEmailVerificationAsync(factory);

        Assert.Equal(ReversePremiumTrialGroup.Control, user.ReversePremiumTrialGroup);
        Assert.Null(user.ReversePremiumTrialEndDate);
    }

    [Fact]
    public async Task MarketingPremiumSignup_IsSavedAsIneligible()
    {
        var factory = CreateFactory(flagEnabled: true, trialPercentage: 100);

        var user = await RegisterViaEmailVerificationAsync(factory, MarketingInitiativeConstants.Premium);

        Assert.Equal(ReversePremiumTrialGroup.Ineligible, user.ReversePremiumTrialGroup);
        Assert.Null(user.ReversePremiumTrialEndDate);
    }

    [Fact]
    public async Task StandardSignup_WhenFlagIsOff_IsNotEvaluated()
    {
        var factory = CreateFactory(flagEnabled: false, trialPercentage: 100);

        var user = await RegisterViaEmailVerificationAsync(factory);

        Assert.Null(user.ReversePremiumTrialGroup);
        Assert.Null(user.ReversePremiumTrialEndDate);
    }
}
