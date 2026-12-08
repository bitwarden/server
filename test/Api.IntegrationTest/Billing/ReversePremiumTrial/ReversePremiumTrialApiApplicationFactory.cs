using Bit.Api.IntegrationTest.Factories;
using Bit.Core;
using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Pricing;
using Bit.Core.Entities;
using Bit.Core.Platform.Push;
using Bit.Core.Repositories;
using Bitwarden.Server.Sdk.Features;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;
using PremiumPlan = Bit.Core.Billing.Pricing.Premium.Plan;
using PremiumPurchasable = Bit.Core.Billing.Pricing.Premium.Purchasable;

namespace Bit.Api.IntegrationTest.Billing.ReversePremiumTrial;

/// <summary>
/// An API host for reverse Premium trial tests. The trial flag is set per test, and attachments and Send files are
/// written to a private temporary directory, so file features run through the real local storage services rather
/// than the no-op ones.
/// </summary>
public class ReversePremiumTrialApiApplicationFactory : ApiApplicationFactory
{
    private const long BytesPerGb = 1073741824L;
    private const int PremiumPlanStorageGb = 3;

    private static readonly PremiumPlan PremiumPlan = new()
    {
        Name = "Premium",
        Available = true,
        Seat = new PremiumPurchasable { StripePriceId = "premium-annually", Price = 10 },
        Storage = new PremiumPurchasable
        {
            StripePriceId = "personal-storage-gb-annually",
            Price = 4,
            Provided = PremiumPlanStorageGb,
        },
    };

    private readonly string _storageRoot =
        Path.Combine(Path.GetTempPath(), $"pm45170-rt-{Guid.NewGuid():N}");

    public ReversePremiumTrialApiApplicationFactory()
    {
        UpdateConfiguration("globalSettings:attachment:baseDirectory", Path.Combine(_storageRoot, "attachments"));
        UpdateConfiguration("globalSettings:send:baseDirectory", Path.Combine(_storageRoot, "sends"));
        SubstituteService<IFeatureService>(_ => { });
        // A fixed Premium plan, so no test depends on the pricing service being reachable. Its storage is
        // deliberately not the 1 GB a Free account gets, so the storage tests prove the limit comes from the plan.
        SubstituteService<IPricingClient>(pricingClient =>
        {
            pricingClient.GetAvailablePremiumPlan().Returns(PremiumPlan);
            pricingClient.ListPremiumPlans().Returns([PremiumPlan]);
        });
        SubstituteService<IPushNotificationService>(_ => { });
    }

    public void SetReversePremiumTrialFlag(bool enabled) =>
        GetService<IFeatureService>().IsEnabled(FeatureFlagKeys.PM35254_ReversePremiumTrial).Returns(enabled);

    /// <summary>
    /// Registers a Free account with no reverse Premium trial and returns its access token, taken before any
    /// premium-only two-factor provider is added so the login itself needs no second factor.
    /// </summary>
    /// <remarks>
    /// Identity reads the real feature flag at registration and may enroll the new account, so both trial columns
    /// are cleared here. A test that wants a trial starts one with <see cref="StartReversePremiumTrialAsync"/>.
    /// </remarks>
    public async Task<(User User, string AccessToken)> CreateFreeUserAsync()
    {
        var email = $"reverse-trial-{Guid.NewGuid()}@bitwarden.com";
        var (accessToken, _) = await LoginWithNewAccount(email);
        await using (var databaseContext = GetDatabaseContext())
        {
            var updated = await databaseContext.Users
                .Where(u => u.Email == email)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(u => u.ReversePremiumTrialGroup, (ReversePremiumTrialGroup?)null)
                    .SetProperty(u => u.ReversePremiumTrialEndDate, (DateTime?)null));
            Assert.Equal(1, updated);
        }
        var user = await GetService<IUserRepository>().GetByEmailAsync(email);
        Assert.NotNull(user);
        Assert.False(user.Premium);
        Assert.Null(user.ReversePremiumTrialGroup);
        Assert.Null(user.ReversePremiumTrialEndDate);
        return (user, accessToken);
    }

    /// <summary>
    /// Writes the reverse Premium trial columns with a direct statement. They are insert-only, so
    /// <see cref="IUserRepository.ReplaceAsync"/> cannot set or change them.
    /// </summary>
    public async Task SetReversePremiumTrialAsync(Guid userId, DateTime endDate)
    {
        await using var databaseContext = GetDatabaseContext();
        var updated = await databaseContext.Users
            .Where(u => u.Id == userId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(u => u.ReversePremiumTrialGroup, ReversePremiumTrialGroup.Trial)
                .SetProperty(u => u.ReversePremiumTrialEndDate, endDate));
        Assert.Equal(1, updated);
    }

    public Task StartReversePremiumTrialAsync(Guid userId) =>
        SetReversePremiumTrialAsync(userId, DateTime.UtcNow.AddDays(30));

    public Task ExpireReversePremiumTrialAsync(Guid userId) =>
        SetReversePremiumTrialAsync(userId, DateTime.UtcNow.AddMinutes(-1));

    /// <summary>
    /// The storage the stubbed Premium plan includes.
    /// </summary>
    public static long PremiumPlanStorageBytes => PremiumPlanStorageGb * BytesPerGb;

    public async Task SetStorageUsedAsync(Guid userId, long storageBytes)
    {
        var userRepository = GetService<IUserRepository>();
        var user = await userRepository.GetByIdAsync(userId);
        Assert.NotNull(user);
        user.Storage = storageBytes;
        await userRepository.ReplaceAsync(user);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && Directory.Exists(_storageRoot))
        {
            Directory.Delete(_storageRoot, recursive: true);
        }
    }
}
