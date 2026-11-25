using Bit.Core.AdminConsole.Entities;
using Bit.Core.Billing.Services;
using Bit.Core.Billing.Subscriptions.Schedules;
using Bit.Core.Billing.Subscriptions.Schedules.Enums;
using Bit.Core.Models.Business;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Bitwarden.Server.Sdk.Features;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Stripe;
using Xunit;
using static Bit.Core.Billing.Constants.StripeConstants;

namespace Bit.Core.Test.Billing.Subscriptions.Schedules;

[SutProviderCustomize]
public class SelfServeBlockedQueryTests
{
    private const string _releasedKey = MetadataKeys.ReleasedManualScheduleId;

    private static void EnableFlag(SutProvider<SelfServeBlockedQuery> sutProvider) =>
        sutProvider.GetDependency<IFeatureService>()
            .IsEnabled(FeatureFlagKeys.PM41286_BlockSelfServeOnManualSchedules).Returns(true);

    private static SubscriptionSchedule ActiveSchedule(string? managingSystem = null) => new()
    {
        Id = "sub_sched_1",
        Status = SubscriptionScheduleStatus.Active,
        Metadata = managingSystem == null
            ? new Dictionary<string, string>()
            : new Dictionary<string, string> { [MetadataKeys.ManagingSystem] = managingSystem },
        Phases = []
    };

    private static Subscription SubscriptionWith(SubscriptionSchedule? schedule, Dictionary<string, string>? metadata = null) => new()
    {
        Id = "sub_1",
        ScheduleId = schedule?.Id,
        Schedule = schedule,
        Metadata = metadata ?? new Dictionary<string, string>()
    };

    [Theory, BitAutoData]
    public void Run_FlagOff_ReturnsFalse_EvenWithForeignScheduleAndKey(SutProvider<SelfServeBlockedQuery> sutProvider)
    {
        var subscription = SubscriptionWith(ActiveSchedule(), new Dictionary<string, string> { [_releasedKey] = "sub_sched_1" });

        Assert.False(sutProvider.Sut.Run(subscription));
    }

    [Theory, BitAutoData]
    public void Run_ForeignSchedule_ReturnsTrue(SutProvider<SelfServeBlockedQuery> sutProvider)
    {
        EnableFlag(sutProvider);

        Assert.True(sutProvider.Sut.Run(SubscriptionWith(ActiveSchedule())));
    }

    [Theory, BitAutoData]
    public void Run_UnrecognizedSchedule_ReturnsTrue(SutProvider<SelfServeBlockedQuery> sutProvider)
    {
        EnableFlag(sutProvider);

        Assert.True(sutProvider.Sut.Run(SubscriptionWith(ActiveSchedule("foo"))));
    }

    [Theory]
    [BitAutoData(ManagingSystems.AnnualUpgrade)]
    [BitAutoData(ManagingSystems.BusinessPriceIncrease)]
    [BitAutoData(ManagingSystems.PersonalPriceIncrease)]
    public void Run_OwnSchedules_ReturnsFalse(string managingSystem, SutProvider<SelfServeBlockedQuery> sutProvider)
    {
        EnableFlag(sutProvider);

        Assert.False(sutProvider.Sut.Run(SubscriptionWith(ActiveSchedule(managingSystem))));
    }

    [Theory, BitAutoData]
    public void Run_NoSchedule_ReturnsFalse(SutProvider<SelfServeBlockedQuery> sutProvider)
    {
        EnableFlag(sutProvider);

        Assert.False(sutProvider.Sut.Run(SubscriptionWith(null)));
    }

    [Theory, BitAutoData]
    public void Run_KeySetNoSchedule_ReturnsTrue(SutProvider<SelfServeBlockedQuery> sutProvider)
    {
        EnableFlag(sutProvider);
        var subscription = SubscriptionWith(null, new Dictionary<string, string> { [_releasedKey] = "sub_sched_1" });

        Assert.True(sutProvider.Sut.Run(subscription));
    }

    [Theory, BitAutoData]
    public void Run_KeyEmptyString_ReturnsFalse(SutProvider<SelfServeBlockedQuery> sutProvider)
    {
        EnableFlag(sutProvider);
        var subscription = SubscriptionWith(null, new Dictionary<string, string> { [_releasedKey] = "" });

        Assert.False(sutProvider.Sut.Run(subscription));
    }

    [Theory, BitAutoData]
    public void Run_ScheduleIdSetButNotExpanded_Throws(SutProvider<SelfServeBlockedQuery> sutProvider)
    {
        EnableFlag(sutProvider);
        var subscription = new Subscription { Id = "sub_1", ScheduleId = "sub_sched_1", Schedule = null };

        Assert.Throws<InvalidOperationException>(() => sutProvider.Sut.Run(subscription));
    }

    [Theory, BitAutoData]
    public void Run_FlagOff_ScheduleIdSetButNotExpanded_ReturnsFalse(SutProvider<SelfServeBlockedQuery> sutProvider)
    {
        var subscription = new Subscription { Id = "sub_1", ScheduleId = "sub_sched_1", Schedule = null };

        Assert.False(sutProvider.Sut.Run(subscription));
    }

    [Theory, BitAutoData]
    public void Run_ListedSchedule_UsesListedScheduleNotSubscriptionSchedule(SutProvider<SelfServeBlockedQuery> sutProvider)
    {
        EnableFlag(sutProvider);
        // The subscription's own schedule is ours; the listed one is hand-made.
        var subscription = SubscriptionWith(ActiveSchedule(ManagingSystems.AnnualUpgrade));

        Assert.True(sutProvider.Sut.Run(subscription, ActiveSchedule()));
    }

    [Theory, BitAutoData]
    public void Run_ListedScheduleNull_ReturnsFalse(SutProvider<SelfServeBlockedQuery> sutProvider)
    {
        EnableFlag(sutProvider);
        var subscription = SubscriptionWith(ActiveSchedule());

        Assert.False(sutProvider.Sut.Run(subscription, null));
    }

    [Theory, BitAutoData]
    public void Run_BillingSubscription_OwnershipNull_ReturnsFalse(SutProvider<SelfServeBlockedQuery> sutProvider)
    {
        EnableFlag(sutProvider);
        var subscription = new SubscriptionInfo.BillingSubscription(new Subscription { ScheduleId = "sub_sched_1" });

        Assert.False(sutProvider.Sut.Run(subscription));
    }

    [Theory, BitAutoData]
    public void Run_BillingSubscription_KeySet_ReturnsTrue_EvenWhenOwnershipNull(SutProvider<SelfServeBlockedQuery> sutProvider)
    {
        EnableFlag(sutProvider);
        var subscription = new SubscriptionInfo.BillingSubscription(new Subscription
        {
            ScheduleId = "sub_sched_1",
            Metadata = new Dictionary<string, string> { [_releasedKey] = "sub_sched_0" }
        });

        Assert.True(sutProvider.Sut.Run(subscription));
    }

    [Theory, BitAutoData]
    public void Run_BillingSubscription_Foreign_ReturnsTrue(SutProvider<SelfServeBlockedQuery> sutProvider)
    {
        EnableFlag(sutProvider);
        var subscription = new SubscriptionInfo.BillingSubscription(new Subscription())
        {
            ScheduleOwnership = SubscriptionScheduleOwnership.Foreign
        };

        Assert.True(sutProvider.Sut.Run(subscription));
    }

    [Theory, BitAutoData]
    public void Run_BillingSubscription_Null_ReturnsFalse(SutProvider<SelfServeBlockedQuery> sutProvider)
    {
        EnableFlag(sutProvider);

        Assert.False(sutProvider.Sut.Run((SubscriptionInfo.BillingSubscription?)null));
    }

    [Theory, BitAutoData]
    public async Task RunAsync_FlagOff_DoesNotCallStripe(
        Organization organization,
        SutProvider<SelfServeBlockedQuery> sutProvider)
    {
        Assert.False(await sutProvider.Sut.RunAsync(organization));

        await sutProvider.GetDependency<IStripeAdapter>()
            .DidNotReceiveWithAnyArgs().GetSubscriptionAsync(default!, default);
    }

    [Theory, BitAutoData]
    public async Task RunAsync_NoGatewaySubscriptionId_DoesNotCallStripe(
        Organization organization,
        SutProvider<SelfServeBlockedQuery> sutProvider)
    {
        EnableFlag(sutProvider);
        organization.GatewaySubscriptionId = null;

        Assert.False(await sutProvider.Sut.RunAsync(organization));

        await sutProvider.GetDependency<IStripeAdapter>()
            .DidNotReceiveWithAnyArgs().GetSubscriptionAsync(default!, default);
    }

    [Theory, BitAutoData]
    public async Task RunAsync_ForeignSchedule_FetchesWithScheduleExpanded_ReturnsTrue(
        Organization organization,
        SutProvider<SelfServeBlockedQuery> sutProvider)
    {
        EnableFlag(sutProvider);
        sutProvider.GetDependency<IStripeAdapter>()
            .GetSubscriptionAsync(
                organization.GatewaySubscriptionId!,
                Arg.Is<SubscriptionGetOptions>(o => o.Expand.Contains("schedule")))
            .Returns(SubscriptionWith(ActiveSchedule()));

        Assert.True(await sutProvider.Sut.RunAsync(organization));
    }

    [Theory, BitAutoData]
    public async Task RunAsync_StripeThrows_Propagates(
        Organization organization,
        SutProvider<SelfServeBlockedQuery> sutProvider)
    {
        EnableFlag(sutProvider);
        sutProvider.GetDependency<IStripeAdapter>()
            .GetSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionGetOptions>())
            .ThrowsAsync(new StripeException("boom"));

        await Assert.ThrowsAsync<StripeException>(() => sutProvider.Sut.RunAsync(organization));
    }
}
