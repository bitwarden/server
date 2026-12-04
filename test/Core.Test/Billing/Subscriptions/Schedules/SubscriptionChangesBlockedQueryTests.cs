using Bit.Core.AdminConsole.Entities;
using Bit.Core.Billing.Services;
using Bit.Core.Billing.Subscriptions.Schedules;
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
public class SubscriptionChangesBlockedQueryTests
{
    private static void EnableFlag(SutProvider<SubscriptionChangesBlockedQuery> sutProvider) =>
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

    private static Subscription SubscriptionWith(SubscriptionSchedule? schedule) => new()
    {
        Id = "sub_1",
        Status = SubscriptionStatus.Active,
        ScheduleId = schedule?.Id,
        Schedule = schedule
    };

    [Theory, BitAutoData]
    public async Task Run_FlagOff_ReturnsFalse_EvenWithForeignSchedule(
        Organization organization,
        SutProvider<SubscriptionChangesBlockedQuery> sutProvider)
    {
        Assert.False(await sutProvider.Sut.Run(organization, SubscriptionWith(ActiveSchedule())));
    }

    [Theory, BitAutoData]
    public async Task Run_ForeignSchedule_ReturnsTrue(
        Organization organization,
        SutProvider<SubscriptionChangesBlockedQuery> sutProvider)
    {
        EnableFlag(sutProvider);

        Assert.True(await sutProvider.Sut.Run(organization, SubscriptionWith(ActiveSchedule())));
    }

    [Theory, BitAutoData]
    public async Task Run_UnrecognizedSchedule_ReturnsTrue(
        Organization organization,
        SutProvider<SubscriptionChangesBlockedQuery> sutProvider)
    {
        EnableFlag(sutProvider);

        Assert.True(await sutProvider.Sut.Run(organization, SubscriptionWith(ActiveSchedule("foo"))));
    }

    [Theory]
    [BitAutoData(ManagingSystems.AnnualUpgrade)]
    [BitAutoData(ManagingSystems.BusinessPriceIncrease)]
    [BitAutoData(ManagingSystems.PersonalPriceIncrease)]
    public async Task Run_OwnSchedules_ReturnsFalse(
        string managingSystem,
        Organization organization,
        SutProvider<SubscriptionChangesBlockedQuery> sutProvider)
    {
        EnableFlag(sutProvider);

        Assert.False(await sutProvider.Sut.Run(organization, SubscriptionWith(ActiveSchedule(managingSystem))));
    }

    [Theory, BitAutoData]
    public async Task Run_NoSchedule_ReturnsFalse(
        Organization organization,
        SutProvider<SubscriptionChangesBlockedQuery> sutProvider)
    {
        EnableFlag(sutProvider);

        Assert.False(await sutProvider.Sut.Run(organization, SubscriptionWith(null)));
    }

    [Theory, BitAutoData]
    public async Task Run_ScheduleIdSetButNotExpanded_Throws(
        Organization organization,
        SutProvider<SubscriptionChangesBlockedQuery> sutProvider)
    {
        EnableFlag(sutProvider);
        var subscription = new Subscription { Id = "sub_passed", ScheduleId = "sub_sched_1", Schedule = null };

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => sutProvider.Sut.Run(organization, subscription));

        Assert.Contains("sub_passed", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task Run_NoSubscriptionPassedIn_FetchedScheduleNotExpanded_ThrowsNamingFetchedSubscription(
        Organization organization,
        SutProvider<SubscriptionChangesBlockedQuery> sutProvider)
    {
        EnableFlag(sutProvider);
        sutProvider.GetDependency<IStripeAdapter>()
            .GetSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionGetOptions>())
            .Returns(new Subscription { Id = "sub_fetched", ScheduleId = "sub_sched_1", Schedule = null });

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => sutProvider.Sut.Run(organization));

        Assert.Contains("sub_fetched", exception.Message);
    }

    [Theory, BitAutoData]
    public async Task Run_SubscriptionPassedIn_DoesNotCallStripe(
        Organization organization,
        SutProvider<SubscriptionChangesBlockedQuery> sutProvider)
    {
        EnableFlag(sutProvider);

        await sutProvider.Sut.Run(organization, SubscriptionWith(null));

        await sutProvider.GetDependency<IStripeAdapter>()
            .DidNotReceiveWithAnyArgs().GetSubscriptionAsync(default!, default);
    }

    [Theory, BitAutoData]
    public async Task Run_NoSubscriptionPassedIn_FlagOff_DoesNotCallStripe(
        Organization organization,
        SutProvider<SubscriptionChangesBlockedQuery> sutProvider)
    {
        Assert.False(await sutProvider.Sut.Run(organization));

        await sutProvider.GetDependency<IStripeAdapter>()
            .DidNotReceiveWithAnyArgs().GetSubscriptionAsync(default!, default);
    }

    [Theory, BitAutoData]
    public async Task Run_NoSubscriptionPassedIn_NoGatewaySubscriptionId_DoesNotCallStripe(
        Organization organization,
        SutProvider<SubscriptionChangesBlockedQuery> sutProvider)
    {
        EnableFlag(sutProvider);
        organization.GatewaySubscriptionId = null;

        Assert.False(await sutProvider.Sut.Run(organization));

        await sutProvider.GetDependency<IStripeAdapter>()
            .DidNotReceiveWithAnyArgs().GetSubscriptionAsync(default!, default);
    }

    [Theory, BitAutoData]
    public async Task Run_NoSubscriptionPassedIn_FetchesWithScheduleExpanded(
        Organization organization,
        SutProvider<SubscriptionChangesBlockedQuery> sutProvider)
    {
        EnableFlag(sutProvider);
        sutProvider.GetDependency<IStripeAdapter>()
            .GetSubscriptionAsync(
                organization.GatewaySubscriptionId!,
                Arg.Is<SubscriptionGetOptions>(o => o.Expand.Contains("schedule")))
            .Returns(SubscriptionWith(ActiveSchedule()));

        Assert.True(await sutProvider.Sut.Run(organization));
    }

    [Theory, BitAutoData]
    public async Task Run_NoSubscriptionPassedIn_StripeThrows_Propagates(
        Organization organization,
        SutProvider<SubscriptionChangesBlockedQuery> sutProvider)
    {
        EnableFlag(sutProvider);
        sutProvider.GetDependency<IStripeAdapter>()
            .GetSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionGetOptions>())
            .ThrowsAsync(new StripeException("boom"));

        await Assert.ThrowsAsync<StripeException>(() => sutProvider.Sut.Run(organization));
    }
}
