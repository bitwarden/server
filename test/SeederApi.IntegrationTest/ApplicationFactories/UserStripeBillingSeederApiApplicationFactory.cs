using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Seeder.Data.Enums;
using Bit.Seeder.Options;
using Bit.Seeder.Services;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using NSubstitute.ClearExtensions;

namespace Bit.SeederApi.IntegrationTest.ApplicationFactories;

/// <summary>
/// The default SeederApi host with a substitute <see cref="IUserStripeBillingService"/>, so nothing reaches Stripe
/// or the pricing service.
/// </summary>
public class UserStripeBillingSeederApiApplicationFactory : SeederApiApplicationFactory
{
    private readonly IUserStripeBillingService _billingService;

    /// <summary>
    /// Builds the host and creates its database schema.
    /// </summary>
    public UserStripeBillingSeederApiApplicationFactory()
        : this(Substitute.For<IUserStripeBillingService>())
    {
    }

    private UserStripeBillingSeederApiApplicationFactory(IUserStripeBillingService billingService)
        : base(DefaultOptions with
        {
            ConfigureServices = services =>
            {
                services.RemoveAll<IUserStripeBillingService>();
                services.AddSingleton(billingService);
            }
        })
    {
        _billingService = billingService;
    }

    /// <summary>
    /// Makes billing succeed: the billed user gets premium until <paramref name="premiumExpirationDate"/>, the
    /// Stripe gateway ids and <paramref name="maxStorageGb"/>.
    /// </summary>
    internal void SimulateBillingSucceeds(
        string customerId, string subscriptionId, DateTime premiumExpirationDate, short maxStorageGb)
    {
        _billingService
            .When(s => s.CreateSubscriptionAsync(
                Arg.Any<User>(), Arg.Any<UserSubscriptionType>(), Arg.Any<StripeBillingProfile>()))
            .Do(call =>
            {
                var user = call.Arg<User>();
                user.Premium = true;
                user.PremiumExpirationDate = premiumExpirationDate;
                user.Gateway = GatewayType.Stripe;
                user.GatewayCustomerId = customerId;
                user.GatewaySubscriptionId = subscriptionId;
                user.MaxStorageGb = maxStorageGb;
            });
    }

    /// <summary>
    /// Makes billing throw an <see cref="InvalidOperationException"/> with <paramref name="message"/>.
    /// </summary>
    internal void SimulateBillingFails(string message, Exception innerException)
    {
        _billingService
            .CreateSubscriptionAsync(Arg.Any<User>(), Arg.Any<UserSubscriptionType>(), Arg.Any<StripeBillingProfile>())
            .Returns(Task.FromException(new InvalidOperationException(message, innerException)));
    }

    /// <summary>
    /// Fails the test if any user was billed since the last <see cref="ResetBilling"/>.
    /// </summary>
    internal Task AssertNotBilledAsync() =>
        _billingService.DidNotReceiveWithAnyArgs().CreateSubscriptionAsync(default!, default, default!);

    /// <summary>
    /// Clears the simulated billing outcome and the recorded billing calls.
    /// </summary>
    internal void ResetBilling() => _billingService.ClearSubstitute(ClearOptions.All);
}
