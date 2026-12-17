using Bit.Core.AdminConsole.Entities;
using Bit.Core.Billing.Organizations;
using Bit.Core.Billing.Pricing;
using Bit.Core.Billing.Services;
using Bit.Core.Billing.Subscriptions.Commands;
using Bit.Core.Billing.Subscriptions.Schedules;
using Bit.Core.Entities;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Stripe;
using Xunit;
using static Bit.Core.Billing.Constants.StripeConstants;

namespace Bit.Core.Test.Billing.Subscriptions.Commands;

public class ReinstateSubscriptionCommandTests
{
    private readonly IPriceIncreaseScheduler _priceIncreaseScheduler = Substitute.For<IPriceIncreaseScheduler>();
    private readonly IStripeAdapter _stripeAdapter = Substitute.For<IStripeAdapter>();
    private readonly ISubscriptionChangesBlockedQuery _subscriptionChangesBlockedQuery = Substitute.For<ISubscriptionChangesBlockedQuery>();
    private readonly ILogger<ReinstateSubscriptionCommand> _logger = Substitute.For<ILogger<ReinstateSubscriptionCommand>>();
    private readonly ReinstateSubscriptionCommand _command;

    public ReinstateSubscriptionCommandTests()
    {
        _command = new ReinstateSubscriptionCommand(_logger, _stripeAdapter, _priceIncreaseScheduler, _subscriptionChangesBlockedQuery);
    }

    [Fact]
    public async Task Run_SubscriptionNotPendingCancellation_ReturnsBadRequest()
    {
        var user = new User { GatewaySubscriptionId = "sub_1" };

        _stripeAdapter.GetSubscriptionAsync("sub_1", Arg.Any<SubscriptionGetOptions>())
            .Returns(new Subscription { Status = SubscriptionStatus.Active, CancelAt = null });

        var result = await _command.Run(user);

        Assert.True(result.IsT1);
        Assert.Equal("Subscription is not pending cancellation.", result.AsT1.Response);
    }

    [Fact]
    public async Task Run_NoCancelledDuringDeferredPriceIncreaseMetadata_FallsThroughToStandardReinstate()
    {
        var user = new User { GatewaySubscriptionId = "sub_1" };

        _stripeAdapter.GetSubscriptionAsync("sub_1", Arg.Any<SubscriptionGetOptions>())
            .Returns(new Subscription
            {
                Id = "sub_1",
                Status = SubscriptionStatus.Active,
                CancelAt = DateTime.UtcNow.AddDays(30),
                CustomerId = "cus_1",
                Metadata = new Dictionary<string, string> { ["userId"] = user.Id.ToString() },
                Items = new StripeList<SubscriptionItem> { Data = [] }
            });

        var result = await _command.Run(user);

        Assert.True(result.Success);
        await _stripeAdapter.DidNotReceiveWithAnyArgs()
            .UpdateSubscriptionScheduleAsync(Arg.Any<string>(), Arg.Any<SubscriptionScheduleUpdateOptions>());
        await _priceIncreaseScheduler.DidNotReceiveWithAnyArgs()
            .ScheduleForSubscription(Arg.Any<Subscription>());
        await _stripeAdapter.Received(1).UpdateSubscriptionAsync("sub_1",
            Arg.Is<SubscriptionUpdateOptions>(o => o.CancelAtPeriodEnd == false));
    }

    [Fact]
    public async Task Run_CancelledDuringDeferredPriceIncrease_RecreatesScheduleAndClearsFlag()
    {
        var user = new User { GatewaySubscriptionId = "sub_1" };

        _stripeAdapter.GetSubscriptionAsync("sub_1", Arg.Any<SubscriptionGetOptions>())
            .Returns(new Subscription
            {
                Id = "sub_1",
                Status = SubscriptionStatus.Active,
                CancelAt = DateTime.UtcNow.AddDays(30),
                CustomerId = "cus_1",
                Metadata = new Dictionary<string, string>
                {
                    ["userId"] = user.Id.ToString(),
                    [MetadataKeys.CancelledDuringDeferredPriceIncrease] = "true"
                },
                Items = new StripeList<SubscriptionItem> { Data = [] }
            });

        var result = await _command.Run(user);

        Assert.True(result.Success);
        await _stripeAdapter.Received(1).UpdateSubscriptionAsync("sub_1",
            Arg.Is<SubscriptionUpdateOptions>(o =>
                o.CancelAtPeriodEnd == false &&
                o.Metadata[MetadataKeys.CancelledDuringDeferredPriceIncrease] == ""));
        await _priceIncreaseScheduler.Received(1).ScheduleForSubscription(Arg.Any<Subscription>());
    }

    [Fact]
    public async Task Run_Organization_CancelledDuringDeferredPriceIncrease_RecreatesScheduleAndClearsFlag()
    {
        var organizationId = Guid.NewGuid();
        var organization = new Organization { Id = organizationId, GatewaySubscriptionId = "sub_1" };

        _stripeAdapter.GetSubscriptionAsync("sub_1", Arg.Any<SubscriptionGetOptions>())
            .Returns(new Subscription
            {
                Id = "sub_1",
                Status = SubscriptionStatus.Active,
                CancelAt = DateTime.UtcNow.AddDays(30),
                CustomerId = "cus_1",
                Metadata = new Dictionary<string, string>
                {
                    ["organizationId"] = organizationId.ToString(),
                    [MetadataKeys.CancelledDuringDeferredPriceIncrease] = "true"
                },
                Items = new StripeList<SubscriptionItem> { Data = [] }
            });

        var result = await _command.Run(organization);

        Assert.True(result.Success);
        await _stripeAdapter.Received(1).UpdateSubscriptionAsync("sub_1",
            Arg.Is<SubscriptionUpdateOptions>(o =>
                o.CancelAtPeriodEnd == false &&
                o.Metadata[MetadataKeys.CancelledDuringDeferredPriceIncrease] == ""));
        await _priceIncreaseScheduler.Received(1).ScheduleForSubscription(Arg.Any<Subscription>());
    }

    private static Subscription PendingCancellationSubscription() => new()
    {
        Id = "sub_1",
        Status = SubscriptionStatus.Active,
        CancelAt = DateTime.UtcNow.AddDays(30),
        CustomerId = "cus_1",
        Metadata = new Dictionary<string, string>(),
        Items = new StripeList<SubscriptionItem> { Data = [] }
    };

    [Fact]
    public async Task Run_Organization_Blocked_RefusesWithoutStripeUpdate()
    {
        var organization = new Organization { Id = Guid.NewGuid(), GatewaySubscriptionId = "sub_1" };
        var subscription = PendingCancellationSubscription();

        _stripeAdapter.GetSubscriptionAsync("sub_1", Arg.Any<SubscriptionGetOptions>()).Returns(subscription);
        _subscriptionChangesBlockedQuery.Run(Arg.Any<Organization>(), subscription).Returns(true);

        var result = await _command.Run(organization);

        Assert.True(result.IsT1);
        Assert.Equal(SubscriptionChangesBlockedErrors.Message, result.AsT1.Response);
        await _stripeAdapter.DidNotReceiveWithAnyArgs()
            .UpdateSubscriptionAsync(default!, default!);
        await _priceIncreaseScheduler.DidNotReceiveWithAnyArgs()
            .ScheduleForSubscription(default!, default);
    }

    [Fact]
    public async Task Run_Organization_NotBlocked_ReinstatesAsToday()
    {
        var organization = new Organization { Id = Guid.NewGuid(), GatewaySubscriptionId = "sub_1" };
        var subscription = PendingCancellationSubscription();

        _stripeAdapter.GetSubscriptionAsync("sub_1", Arg.Any<SubscriptionGetOptions>()).Returns(subscription);
        _subscriptionChangesBlockedQuery.Run(Arg.Any<Organization>(), subscription).Returns(false);

        var result = await _command.Run(organization);

        Assert.True(result.Success);
        await _stripeAdapter.Received(1).UpdateSubscriptionAsync("sub_1",
            Arg.Is<SubscriptionUpdateOptions>(o => o.CancelAtPeriodEnd == false));
    }

    [Fact]
    public async Task Run_User_DoesNotCheckSubscriptionChangesBlocked()
    {
        var user = new User { GatewaySubscriptionId = "sub_1" };
        var subscription = PendingCancellationSubscription();

        _stripeAdapter.GetSubscriptionAsync("sub_1", Arg.Any<SubscriptionGetOptions>()).Returns(subscription);
        _subscriptionChangesBlockedQuery.Run(Arg.Any<Organization>(), subscription).Returns(true);

        var result = await _command.Run(user);

        Assert.True(result.Success);
        await _subscriptionChangesBlockedQuery.DidNotReceiveWithAnyArgs().Run(default!, default);
        await _stripeAdapter.Received(1).UpdateSubscriptionAsync("sub_1",
            Arg.Is<SubscriptionUpdateOptions>(o => o.CancelAtPeriodEnd == false));
    }

    [Fact]
    public async Task Run_FetchesSubscriptionWithRequiredExpansions()
    {
        var user = new User { GatewaySubscriptionId = "sub_1" };

        _stripeAdapter.GetSubscriptionAsync("sub_1", Arg.Any<SubscriptionGetOptions>())
            .Returns(new Subscription { Status = SubscriptionStatus.Active, CancelAt = null });

        await _command.Run(user);

        // ScheduleForSubscription reads Source.Coupon (moved under Source by the 2025-09-30.clover
        // refactor), so the fetch must expand through source.coupon or the coupon comes back unexpanded.
        await _stripeAdapter.Received(1).GetSubscriptionAsync(
            "sub_1",
            Arg.Is<SubscriptionGetOptions>(o =>
                o.Expand != null &&
                o.Expand.Contains("discounts.source.coupon") &&
                o.Expand.Contains("customer.discount.source.coupon") &&
                o.Expand.Contains("schedule")));
    }
}
