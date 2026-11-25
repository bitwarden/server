using Bit.Core.AdminConsole.Entities;
using Bit.Core.Billing.Commands;
using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Organizations.Commands;
using Bit.Core.Billing.Organizations.Models;
using Bit.Core.Billing.Pricing;
using Bit.Core.Billing.Services;
using Bit.Core.Billing.Subscriptions.Schedules;
using Bit.Core.Entities;
using Bit.Core.Exceptions;
using Bit.Core.OrganizationFeatures.OrganizationSponsorships.FamiliesForEnterprise.Cloud;
using Bit.Core.Repositories;
using Bit.Core.Test.AutoFixture.OrganizationSponsorshipFixtures;
using Bit.Core.Test.Billing.Mocks;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Bitwarden.Server.Sdk.Features;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Stripe;
using Xunit;
using static Bit.Core.Billing.Constants.StripeConstants;

namespace Bit.Core.Test.OrganizationFeatures.OrganizationSponsorships.FamiliesForEnterprise.Cloud;

[SutProviderCustomize]
[OrganizationSponsorshipCustomize]
public class SetUpSponsorshipCommandTests : FamiliesForEnterpriseTestsBase
{
    [Theory]
    [BitAutoData]
    public async Task SetUpSponsorship_SponsorshipNotFound_ThrowsBadRequest(Organization org,
        SutProvider<SetUpSponsorshipCommand> sutProvider)
    {
        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.SetUpSponsorshipAsync(null, org));

        Assert.Contains("No unredeemed sponsorship offer exists for you.", exception.Message);
        await AssertDidNotSetUpAsync(sutProvider);
    }

    [Theory]
    [BitAutoData]
    public async Task SetUpSponsorship_OrgAlreadySponsored_ThrowsBadRequest(Organization org,
        OrganizationSponsorship sponsorship, OrganizationSponsorship existingSponsorship,
        SutProvider<SetUpSponsorshipCommand> sutProvider)
    {
        sutProvider.GetDependency<IOrganizationSponsorshipRepository>()
            .GetBySponsoredOrganizationIdAsync(org.Id).Returns(existingSponsorship);

        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.SetUpSponsorshipAsync(sponsorship, org));

        Assert.Contains("Cannot redeem a sponsorship offer for an organization that is already sponsored. Revoke existing sponsorship first.", exception.Message);
        await AssertDidNotSetUpAsync(sutProvider);
    }

    [Theory]
    [BitMemberAutoData(nameof(FamiliesPlanTypes))]
    public async Task SetUpSponsorship_TooLongSinceLastSync_ThrowsBadRequest(PlanType planType, Organization org,
        OrganizationSponsorship sponsorship,
        SutProvider<SetUpSponsorshipCommand> sutProvider)
    {
        org.PlanType = planType;
        sponsorship.LastSyncDate = DateTime.UtcNow.AddDays(-365);

        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.SetUpSponsorshipAsync(sponsorship, org));

        Assert.Contains("This sponsorship offer is more than 6 months old and has expired.", exception.Message);
        await sutProvider.GetDependency<IOrganizationSponsorshipRepository>()
            .Received(1)
            .DeleteAsync(sponsorship);
        await AssertDidNotSetUpAsync(sutProvider);
    }

    [Theory]
    [BitMemberAutoData(nameof(NonFamiliesPlanTypes))]
    public async Task SetUpSponsorship_OrgNotFamilies_ThrowsBadRequest(PlanType planType,
        OrganizationSponsorship sponsorship, Organization org,
        SutProvider<SetUpSponsorshipCommand> sutProvider)
    {
        org.PlanType = planType;
        sponsorship.LastSyncDate = DateTime.UtcNow;

        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.SetUpSponsorshipAsync(sponsorship, org));

        Assert.Contains("Can only redeem sponsorship offer on families organizations.", exception.Message);
        await AssertDidNotSetUpAsync(sutProvider);
    }

    [Theory]
    [BitMemberAutoData(nameof(FamiliesPlanTypes))]
    public async Task SetUpSponsorship_FeatureFlagOff_UsesSponsorOrganizationAsync(PlanType planType,
        OrganizationSponsorship sponsorship, Organization org,
        SutProvider<SetUpSponsorshipCommand> sutProvider)
    {
        org.PlanType = planType;
        sponsorship.LastSyncDate = DateTime.UtcNow;
        ArrangeSubscription(sutProvider, new Subscription { Id = "sub_123" });

        sutProvider.GetDependency<IFeatureService>()
            .IsEnabled(FeatureFlagKeys.PM32581_UseUpdateOrganizationSubscriptionCommand)
            .Returns(false);

        await sutProvider.Sut.SetUpSponsorshipAsync(sponsorship, org);

        await sutProvider.GetDependency<IStripePaymentService>()
            .Received(1)
            .SponsorOrganizationAsync(org, sponsorship);
        await sutProvider.GetDependency<IUpdateOrganizationSubscriptionCommand>()
            .DidNotReceiveWithAnyArgs()
            .Run(default, default);
        await AssertDidSetUpAsync(sutProvider, sponsorship, org);
    }

    [Theory]
    [BitMemberAutoData(nameof(FamiliesPlanTypes))]
    public async Task SetUpSponsorship_FeatureFlagOn_CommandReturnsBadRequest_ThrowsBadRequestException(PlanType planType,
        OrganizationSponsorship sponsorship, Organization org,
        SutProvider<SetUpSponsorshipCommand> sutProvider)
    {
        org.PlanType = planType;
        sponsorship.LastSyncDate = DateTime.UtcNow;
        ArrangeSubscription(sutProvider, new Subscription { Id = "sub_123" });

        sutProvider.GetDependency<IFeatureService>()
            .IsEnabled(FeatureFlagKeys.PM32581_UseUpdateOrganizationSubscriptionCommand)
            .Returns(true);
        sutProvider.GetDependency<IPricingClient>()
            .GetPlanOrThrow(planType)
            .Returns(MockPlans.Get(planType));

        BillingCommandResult<Subscription> badRequest = new BadRequest("blocked");
        sutProvider.GetDependency<IUpdateOrganizationSubscriptionCommand>()
            .Run(org, Arg.Any<OrganizationSubscriptionChangeSet>())
            .Returns(badRequest);

        var exception = await Assert.ThrowsAsync<BadRequestException>(
            () => sutProvider.Sut.SetUpSponsorshipAsync(sponsorship, org));

        Assert.Equal("blocked", exception.Message);
    }

    [Theory]
    [BitMemberAutoData(nameof(FamiliesPlanTypes))]
    public async Task SetUpSponsorship_FeatureFlagOn_UsesUpdateOrganizationSubscriptionCommand(PlanType planType,
        OrganizationSponsorship sponsorship, Organization org,
        SutProvider<SetUpSponsorshipCommand> sutProvider)
    {
        org.PlanType = planType;
        sponsorship.LastSyncDate = DateTime.UtcNow;
        ArrangeSubscription(sutProvider, new Subscription { Id = "sub_123" });

        sutProvider.GetDependency<IFeatureService>()
            .IsEnabled(FeatureFlagKeys.PM32581_UseUpdateOrganizationSubscriptionCommand)
            .Returns(true);

        var existingPlan = MockPlans.Get(planType);
        sutProvider.GetDependency<IPricingClient>()
            .GetPlanOrThrow(planType)
            .Returns(existingPlan);

        var expectedPeriodEnd = DateTime.UtcNow.AddYears(1);
        var subscription = new Subscription
        {
            Items = new StripeList<SubscriptionItem>
            {
                Data = [new SubscriptionItem { CurrentPeriodEnd = expectedPeriodEnd }]
            }
        };
        BillingCommandResult<Subscription> successResult = subscription;
        sutProvider.GetDependency<IUpdateOrganizationSubscriptionCommand>()
            .Run(org, Arg.Any<OrganizationSubscriptionChangeSet>())
            .Returns(successResult);

        await sutProvider.Sut.SetUpSponsorshipAsync(sponsorship, org);

        await sutProvider.GetDependency<IUpdateOrganizationSubscriptionCommand>()
            .Received(1)
            .Run(org, Arg.Any<OrganizationSubscriptionChangeSet>());
        await sutProvider.GetDependency<IStripePaymentService>()
            .DidNotReceiveWithAnyArgs()
            .SponsorOrganizationAsync(default, default);
        Assert.Equal(expectedPeriodEnd, org.ExpirationDate);
        Assert.Equal(expectedPeriodEnd, sponsorship.ValidUntil);
        await AssertDidSetUpAsync(sutProvider, sponsorship, org);
    }

    private static async Task AssertDidNotSetUpAsync(SutProvider<SetUpSponsorshipCommand> sutProvider)
    {
        await sutProvider.GetDependency<IStripePaymentService>()
            .DidNotReceiveWithAnyArgs()
            .SponsorOrganizationAsync(default, default);
        await sutProvider.GetDependency<IUpdateOrganizationSubscriptionCommand>()
            .DidNotReceiveWithAnyArgs()
            .Run(default, default);
        await sutProvider.GetDependency<IOrganizationRepository>()
            .DidNotReceiveWithAnyArgs()
            .UpsertAsync(default);
        await sutProvider.GetDependency<IOrganizationSponsorshipRepository>()
            .DidNotReceiveWithAnyArgs()
            .UpsertAsync(default);
    }

    [Theory]
    [BitMemberAutoData(nameof(FamiliesPlanTypes))]
    public async Task SetUpSponsorship_WithGatewayIds_ReleasesSchedule(PlanType planType,
        OrganizationSponsorship sponsorship, Organization org,
        SutProvider<SetUpSponsorshipCommand> sutProvider)
    {
        org.PlanType = planType;
        org.GatewaySubscriptionId = "sub_123";
        org.GatewayCustomerId = "cus_123";
        sponsorship.LastSyncDate = DateTime.UtcNow;
        ArrangeSubscription(sutProvider, new Subscription { Id = "sub_123" });

        sutProvider.GetDependency<IFeatureService>()
            .IsEnabled(FeatureFlagKeys.PM32581_UseUpdateOrganizationSubscriptionCommand)
            .Returns(false);

        await sutProvider.Sut.SetUpSponsorshipAsync(sponsorship, org);

        await sutProvider.GetDependency<IStripeAdapter>()
            .Received(1)
            .GetSubscriptionAsync("sub_123", Arg.Is<SubscriptionGetOptions>(o => o.Expand.Contains("schedule")));
        await sutProvider.GetDependency<IPriceIncreaseScheduler>()
            .Received(1)
            .ReleaseSchedule(null, null);
        await AssertDidSetUpAsync(sutProvider, sponsorship, org);
    }

    [Theory]
    [BitMemberAutoData(nameof(FamiliesPlanTypes))]
    public async Task SetUpSponsorship_NullGatewayIds_DoesNotReleaseSchedule(PlanType planType,
        OrganizationSponsorship sponsorship, Organization org,
        SutProvider<SetUpSponsorshipCommand> sutProvider)
    {
        org.PlanType = planType;
        org.GatewaySubscriptionId = null;
        org.GatewayCustomerId = null;
        sponsorship.LastSyncDate = DateTime.UtcNow;

        sutProvider.GetDependency<IFeatureService>()
            .IsEnabled(FeatureFlagKeys.PM32581_UseUpdateOrganizationSubscriptionCommand)
            .Returns(false);

        await sutProvider.Sut.SetUpSponsorshipAsync(sponsorship, org);

        await sutProvider.GetDependency<IStripeAdapter>()
            .DidNotReceiveWithAnyArgs()
            .GetSubscriptionAsync(default!, default);
        await sutProvider.GetDependency<IPriceIncreaseScheduler>()
            .DidNotReceiveWithAnyArgs()
            .ReleaseSchedule(default, default);
        await AssertDidSetUpAsync(sutProvider, sponsorship, org);
    }

    [Theory]
    [BitMemberAutoData(nameof(FamiliesPlanTypes))]
    public async Task SetUpSponsorshipAsync_Blocked_ThrowsAndDoesNotRelease(PlanType planType,
        OrganizationSponsorship sponsorship, Organization org,
        SutProvider<SetUpSponsorshipCommand> sutProvider)
    {
        org.PlanType = planType;
        org.GatewaySubscriptionId = "sub_123";
        org.GatewayCustomerId = "cus_123";
        sponsorship.LastSyncDate = DateTime.UtcNow;
        var subscription = new Subscription
        {
            Id = "sub_123",
            ScheduleId = "sub_sched_foreign",
            Schedule = new SubscriptionSchedule { Id = "sub_sched_foreign", Status = SubscriptionScheduleStatus.Active }
        };
        ArrangeSubscription(sutProvider, subscription);
        sutProvider.GetDependency<ISelfServeBlockedQuery>().Run(subscription).Returns(true);

        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.SetUpSponsorshipAsync(sponsorship, org));

        Assert.Equal(SelfServeBlockedQuery.ErrorMessage, exception.Message);
        await sutProvider.GetDependency<IPriceIncreaseScheduler>()
            .DidNotReceiveWithAnyArgs()
            .ReleaseSchedule(default, default);
        await AssertDidNotSetUpAsync(sutProvider);
    }

    [Theory]
    [BitMemberAutoData(nameof(FamiliesPlanTypes))]
    public async Task SetUpSponsorshipAsync_OwnSchedule_Releases(PlanType planType,
        OrganizationSponsorship sponsorship, Organization org,
        SutProvider<SetUpSponsorshipCommand> sutProvider)
    {
        org.PlanType = planType;
        org.GatewaySubscriptionId = "sub_123";
        org.GatewayCustomerId = "cus_123";
        sponsorship.LastSyncDate = DateTime.UtcNow;
        var schedule = new SubscriptionSchedule
        {
            Id = "sub_sched_own",
            Status = SubscriptionScheduleStatus.Active,
            Metadata = new Dictionary<string, string> { [MetadataKeys.ManagingSystem] = ManagingSystems.PersonalPriceIncrease }
        };
        var subscription = new Subscription { Id = "sub_123", ScheduleId = schedule.Id, Schedule = schedule };
        ArrangeSubscription(sutProvider, subscription);
        sutProvider.GetDependency<ISelfServeBlockedQuery>().Run(subscription).Returns(false);

        sutProvider.GetDependency<IFeatureService>()
            .IsEnabled(FeatureFlagKeys.PM32581_UseUpdateOrganizationSubscriptionCommand)
            .Returns(false);

        await sutProvider.Sut.SetUpSponsorshipAsync(sponsorship, org);

        await sutProvider.GetDependency<IPriceIncreaseScheduler>()
            .Received(1)
            .ReleaseSchedule(schedule, null);
        await AssertDidSetUpAsync(sutProvider, sponsorship, org);
    }

    [Theory]
    [BitMemberAutoData(nameof(FamiliesPlanTypes))]
    public async Task SetUpSponsorshipAsync_SubscriptionMissing_ThrowsAndDoesNotRelease(PlanType planType,
        OrganizationSponsorship sponsorship, Organization org,
        SutProvider<SetUpSponsorshipCommand> sutProvider)
    {
        org.PlanType = planType;
        org.GatewaySubscriptionId = "sub_123";
        org.GatewayCustomerId = "cus_123";
        sponsorship.LastSyncDate = DateTime.UtcNow;
        sutProvider.GetDependency<IStripeAdapter>()
            .GetSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionGetOptions>())
            .ThrowsAsync(new StripeException { StripeError = new StripeError { Code = ErrorCodes.ResourceMissing } });

        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.SetUpSponsorshipAsync(sponsorship, org));

        Assert.Equal("We couldn't find your subscription.", exception.Message);
        await sutProvider.GetDependency<IPriceIncreaseScheduler>()
            .DidNotReceiveWithAnyArgs()
            .ReleaseSchedule(default, default);
        await AssertDidNotSetUpAsync(sutProvider);
    }

    private static void ArrangeSubscription(SutProvider<SetUpSponsorshipCommand> sutProvider, Subscription subscription) =>
        sutProvider.GetDependency<IStripeAdapter>()
            .GetSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionGetOptions>())
            .Returns(subscription);

    private static async Task AssertDidSetUpAsync(SutProvider<SetUpSponsorshipCommand> sutProvider,
        OrganizationSponsorship sponsorship, Organization org)
    {
        await sutProvider.GetDependency<IOrganizationRepository>()
            .Received(1)
            .UpsertAsync(org);
        Assert.Equal(org.Id, sponsorship.SponsoredOrganizationId);
        Assert.Null(sponsorship.OfferedToEmail);
        await sutProvider.GetDependency<IOrganizationSponsorshipRepository>()
            .Received(1)
            .UpsertAsync(sponsorship);
    }
}
