using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Entities.Provider;
using Bit.Core.Billing.Constants;
using Bit.Core.Billing.Models;
using Bit.Core.Billing.Pricing;
using Bit.Core.Billing.Services;
using Bit.Core.Billing.Services.Implementations;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Bitwarden.Server.Sdk.Features;
using Braintree;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NSubstitute.ReturnsExtensions;
using Stripe;
using Xunit;

using static Bit.Core.Test.Billing.Utilities;
using Customer = Stripe.Customer;
using PaymentMethod = Stripe.PaymentMethod;
using Subscription = Stripe.Subscription;

namespace Bit.Core.Test.Billing.Services;

[SutProviderCustomize]
public class SubscriberServiceTests
{
    #region CancelSubscription

    [Theory, BitAutoData]
    public async Task CancelSubscription_SubscriptionInactive_ThrowsBillingException(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var subscription = new Subscription
        {
            Status = "canceled"
        };

        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();

        stripeAdapter
            .GetSubscriptionAsync(organization.GatewaySubscriptionId, Arg.Any<SubscriptionGetOptions>())
            .Returns(subscription);

        await ThrowsBillingExceptionAsync(() =>
            sutProvider.Sut.CancelSubscription(organization, false, new OffboardingSurveyResponse()));

        await stripeAdapter
            .DidNotReceiveWithAnyArgs()
            .UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>());

        await stripeAdapter
            .DidNotReceiveWithAnyArgs()
            .CancelSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionCancelOptions>());
    }

    [Theory, BitAutoData]
    public async Task CancelSubscription_CancelImmediately_BelongsToOrganization_UpdatesSubscription_CancelSubscriptionImmediately(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var userId = Guid.NewGuid();

        const string subscriptionId = "subscription_id";

        var subscription = new Subscription
        {
            Id = subscriptionId,
            Status = "active",
            Metadata = new Dictionary<string, string>
            {
                { "organizationId", "organization_id" }
            }
        };

        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();

        stripeAdapter
            .GetSubscriptionAsync(organization.GatewaySubscriptionId, Arg.Any<SubscriptionGetOptions>())
            .Returns(subscription);

        stripeAdapter.ListSubscriptionSchedulesAsync(Arg.Any<SubscriptionScheduleListOptions>())
            .Returns(new StripeList<SubscriptionSchedule> { Data = [] });

        var offboardingSurveyResponse = new OffboardingSurveyResponse
        {
            UserId = userId,
            Reason = "missing_features",
            Feedback = "Lorem ipsum"
        };

        await sutProvider.Sut.CancelSubscription(organization, true, offboardingSurveyResponse);

        await stripeAdapter
            .Received(1)
            .UpdateSubscriptionAsync(subscriptionId, Arg.Is<SubscriptionUpdateOptions>(
                options => options.Metadata[StripeConstants.MetadataKeys.CancellingUserId] == userId.ToString()));

        await stripeAdapter
            .Received(1)
            .CancelSubscriptionAsync(subscriptionId, Arg.Is<SubscriptionCancelOptions>(options =>
                options.CancellationDetails.Comment == offboardingSurveyResponse.Feedback &&
                options.CancellationDetails.Feedback == offboardingSurveyResponse.Reason));
    }

    [Theory, BitAutoData]
    public async Task CancelSubscription_CancelImmediately_BelongsToUser_CancelSubscriptionImmediately(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var userId = Guid.NewGuid();

        const string subscriptionId = "subscription_id";

        var subscription = new Subscription
        {
            Id = subscriptionId,
            Status = "active",
            Metadata = new Dictionary<string, string>
            {
                { "userId", "user_id" }
            }
        };

        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();

        stripeAdapter
            .GetSubscriptionAsync(organization.GatewaySubscriptionId, Arg.Any<SubscriptionGetOptions>())
            .Returns(subscription);

        stripeAdapter.ListSubscriptionSchedulesAsync(Arg.Any<SubscriptionScheduleListOptions>())
            .Returns(new StripeList<SubscriptionSchedule> { Data = [] });

        var offboardingSurveyResponse = new OffboardingSurveyResponse
        {
            UserId = userId,
            Reason = "missing_features",
            Feedback = "Lorem ipsum"
        };

        await sutProvider.Sut.CancelSubscription(organization, true, offboardingSurveyResponse);

        await stripeAdapter
            .DidNotReceiveWithAnyArgs()
            .UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>());

        await stripeAdapter
            .Received(1)
            .CancelSubscriptionAsync(subscriptionId, Arg.Is<SubscriptionCancelOptions>(options =>
                options.CancellationDetails.Comment == offboardingSurveyResponse.Feedback &&
                options.CancellationDetails.Feedback == offboardingSurveyResponse.Reason));
    }

    [Theory, BitAutoData]
    public async Task CancelSubscription_CancelAtEndOfPeriod_UpdateSubscriptionToCancelAtEndOfPeriod(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var userId = Guid.NewGuid();

        const string subscriptionId = "subscription_id";

        organization.ExpirationDate = DateTime.UtcNow.AddDays(5);

        var subscription = new Subscription
        {
            Id = subscriptionId,
            Status = "active"
        };

        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();

        stripeAdapter
            .GetSubscriptionAsync(organization.GatewaySubscriptionId, Arg.Any<SubscriptionGetOptions>())
            .Returns(subscription);

        stripeAdapter.ListSubscriptionSchedulesAsync(Arg.Any<SubscriptionScheduleListOptions>())
            .Returns(new StripeList<SubscriptionSchedule> { Data = [] });

        var offboardingSurveyResponse = new OffboardingSurveyResponse
        {
            UserId = userId,
            Reason = "missing_features",
            Feedback = "Lorem ipsum"
        };

        await sutProvider.Sut.CancelSubscription(organization, false, offboardingSurveyResponse);

        await stripeAdapter
            .Received(1)
            .UpdateSubscriptionAsync(subscriptionId, Arg.Is<SubscriptionUpdateOptions>(options =>
                options.CancelAtPeriodEnd == true &&
                options.CancellationDetails.Comment == offboardingSurveyResponse.Feedback &&
                options.CancellationDetails.Feedback == offboardingSurveyResponse.Reason &&
                options.Metadata[StripeConstants.MetadataKeys.CancellingUserId] == userId.ToString()));

        await stripeAdapter
            .DidNotReceiveWithAnyArgs()
            .CancelSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionCancelOptions>());
    }

    [Theory, BitAutoData]
    public async Task CancelSubscription_NullSurvey_CancelImmediately_CancelsWithoutMetadataOrDetails(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        const string subscriptionId = "subscription_id";

        var subscription = new Subscription
        {
            Id = subscriptionId,
            Status = "active",
            Metadata = new Dictionary<string, string>
            {
                { "organizationId", "org_id" }
            }
        };

        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();
        stripeAdapter.GetSubscriptionAsync(organization.GatewaySubscriptionId, Arg.Any<SubscriptionGetOptions>()).Returns(subscription);
        stripeAdapter.ListSubscriptionSchedulesAsync(Arg.Any<SubscriptionScheduleListOptions>())
            .Returns(new StripeList<SubscriptionSchedule> { Data = [] });

        await sutProvider.Sut.CancelSubscription(organization, cancelImmediately: true);

        // No metadata update because survey is null, even though subscription has organizationId
        await stripeAdapter
            .DidNotReceiveWithAnyArgs()
            .UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>());

        // Cancel called with no CancellationDetails
        await stripeAdapter
            .Received(1)
            .CancelSubscriptionAsync(subscriptionId, Arg.Is<SubscriptionCancelOptions>(
                options => options.CancellationDetails == null));
    }

    [Theory, BitAutoData]
    public async Task CancelSubscription_NullSurvey_CancelAtEndOfPeriod_SetsCancelAtPeriodEndWithoutMetadataOrDetails(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        const string subscriptionId = "subscription_id";

        var subscription = new Subscription
        {
            Id = subscriptionId,
            Status = "active"
        };

        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();
        stripeAdapter.GetSubscriptionAsync(organization.GatewaySubscriptionId, Arg.Any<SubscriptionGetOptions>()).Returns(subscription);
        stripeAdapter.ListSubscriptionSchedulesAsync(Arg.Any<SubscriptionScheduleListOptions>())
            .Returns(new StripeList<SubscriptionSchedule> { Data = [] });

        await sutProvider.Sut.CancelSubscription(organization, cancelImmediately: false);

        await stripeAdapter
            .Received(1)
            .UpdateSubscriptionAsync(subscriptionId, Arg.Is<SubscriptionUpdateOptions>(options =>
                options.CancelAtPeriodEnd == true &&
                options.Metadata == null &&
                options.CancellationDetails == null));

        await stripeAdapter
            .DidNotReceiveWithAnyArgs()
            .CancelSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionCancelOptions>());
    }

    [Theory, BitAutoData]
    public async Task CancelSubscription_CancelImmediately_WithActiveSchedule_ReleasesScheduleBeforeCancelling(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        const string subscriptionId = "sub_1";
        const string scheduleId = "sched_1";

        var subscription = new Subscription
        {
            Id = subscriptionId,
            Status = "active",
            CustomerId = "cus_1"
        };

        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();
        stripeAdapter.GetSubscriptionAsync(organization.GatewaySubscriptionId, Arg.Any<SubscriptionGetOptions>()).Returns(subscription);
        stripeAdapter.ListSubscriptionSchedulesAsync(Arg.Any<SubscriptionScheduleListOptions>())
            .Returns(new StripeList<SubscriptionSchedule>
            {
                Data =
                [
                    new SubscriptionSchedule
                    {
                        Id = scheduleId,
                        SubscriptionId = subscriptionId,
                        Status = StripeConstants.SubscriptionScheduleStatus.Active
                    }
                ]
            });

        await sutProvider.Sut.CancelSubscription(organization, cancelImmediately: true);

        await sutProvider.GetDependency<IPriceIncreaseScheduler>()
            .Received(1).Release("cus_1", subscriptionId);
        await stripeAdapter.Received(1).CancelSubscriptionAsync(subscriptionId, Arg.Any<SubscriptionCancelOptions>());
    }

    [Theory, BitAutoData]
    public async Task CancelSubscription_PreservesMigrationCohortMetadataOnCancel(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        const string subscriptionId = "sub_1";
        const string cohortId = "some-cohort-id";
        const string cohortName = "A1(a)";

        var subscription = new Subscription
        {
            Id = subscriptionId,
            Status = "active",
            CustomerId = "cus_1",
            Metadata = new Dictionary<string, string>
            {
                { "organizationId", organization.Id.ToString() },
                { StripeConstants.MetadataKeys.MigrationCohortId, cohortId },
                { StripeConstants.MetadataKeys.MigrationCohortName, cohortName }
            }
        };

        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();
        stripeAdapter.GetSubscriptionAsync(organization.GatewaySubscriptionId, Arg.Any<SubscriptionGetOptions>()).Returns(subscription);
        stripeAdapter.ListSubscriptionSchedulesAsync(Arg.Any<SubscriptionScheduleListOptions>())
            .Returns(new StripeList<SubscriptionSchedule> { Data = [] });

        var offboardingSurveyResponse = new OffboardingSurveyResponse
        {
            UserId = Guid.NewGuid(),
            Reason = "too_expensive",
            Feedback = "Too expensive"
        };

        await sutProvider.Sut.CancelSubscription(organization, cancelImmediately: false, offboardingSurveyResponse);

        await stripeAdapter.Received(1).UpdateSubscriptionAsync(subscriptionId,
            Arg.Is<SubscriptionUpdateOptions>(o =>
                !o.Metadata.ContainsKey(StripeConstants.MetadataKeys.MigrationCohortId) &&
                !o.Metadata.ContainsKey(StripeConstants.MetadataKeys.MigrationCohortName)));
    }

    [Theory, BitAutoData]
    public async Task CancelSubscription_CancelImmediately_NoSchedule_ProceedsNormally(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        const string subscriptionId = "sub_1";

        var subscription = new Subscription
        {
            Id = subscriptionId,
            Status = "active",
            CustomerId = "cus_1"
        };

        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();
        stripeAdapter.GetSubscriptionAsync(organization.GatewaySubscriptionId, Arg.Any<SubscriptionGetOptions>()).Returns(subscription);
        stripeAdapter.ListSubscriptionSchedulesAsync(Arg.Any<SubscriptionScheduleListOptions>())
            .Returns(new StripeList<SubscriptionSchedule> { Data = [] });

        await sutProvider.Sut.CancelSubscription(organization, cancelImmediately: true);

        await sutProvider.GetDependency<IPriceIncreaseScheduler>()
            .DidNotReceiveWithAnyArgs().Release(Arg.Any<string>(), Arg.Any<string>());
        await stripeAdapter.Received(1).CancelSubscriptionAsync(subscriptionId, Arg.Any<SubscriptionCancelOptions>());
    }

    [Theory, BitAutoData]
    public async Task CancelSubscription_CancelAtEndOfPeriod_TwoPhaseSchedule_ReleasesScheduleAndSetsCancelAtPeriodEnd(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        const string subscriptionId = "sub_1";
        const string scheduleId = "sched_1";
        var startDate = DateTime.UtcNow;
        var endDate = startDate.AddYears(1);

        var subscription = new Subscription
        {
            Id = subscriptionId,
            Status = "active",
            CustomerId = "cus_1"
        };

        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();
        stripeAdapter.GetSubscriptionAsync(organization.GatewaySubscriptionId, Arg.Any<SubscriptionGetOptions>()).Returns(subscription);
        stripeAdapter.ListSubscriptionSchedulesAsync(Arg.Any<SubscriptionScheduleListOptions>())
            .Returns(new StripeList<SubscriptionSchedule>
            {
                Data =
                [
                    new SubscriptionSchedule
                    {
                        Id = scheduleId,
                        SubscriptionId = subscriptionId,
                        Status = StripeConstants.SubscriptionScheduleStatus.Active,
                        Phases =
                        [
                            new SubscriptionSchedulePhase
                            {
                                StartDate = startDate,
                                EndDate = endDate,
                                Items = [new SubscriptionSchedulePhaseItem { PriceId = "old-price", Quantity = 1 }]
                            },
                            new SubscriptionSchedulePhase
                            {
                                StartDate = endDate,
                                Items = [new SubscriptionSchedulePhaseItem { PriceId = "new-price", Quantity = 1 }]
                            }
                        ]
                    }
                ]
            });

        await sutProvider.Sut.CancelSubscription(organization, cancelImmediately: false);

        await stripeAdapter.Received(1).ReleaseSubscriptionScheduleAsync(scheduleId);
        await stripeAdapter.Received(1).UpdateSubscriptionAsync(subscriptionId,
            Arg.Is<SubscriptionUpdateOptions>(o =>
                o.CancelAtPeriodEnd == true &&
                o.Metadata.ContainsKey(StripeConstants.MetadataKeys.CancelledDuringDeferredPriceIncrease)));

        await stripeAdapter.DidNotReceiveWithAnyArgs()
            .UpdateSubscriptionScheduleAsync(Arg.Any<string>(), Arg.Any<SubscriptionScheduleUpdateOptions>());
        await stripeAdapter.DidNotReceiveWithAnyArgs()
            .CancelSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionCancelOptions>());
    }

    [Theory, BitAutoData]
    public async Task CancelSubscription_CancelAtEndOfPeriod_TwoPhaseSchedule_WithSurvey_ReleasesScheduleAndUpdatesCancellationDetails(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        const string subscriptionId = "sub_1";
        const string scheduleId = "sched_1";
        var userId = Guid.NewGuid();
        var startDate = DateTime.UtcNow;
        var endDate = startDate.AddYears(1);

        var subscription = new Subscription
        {
            Id = subscriptionId,
            Status = "active",
            CustomerId = "cus_1"
        };

        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();
        stripeAdapter.GetSubscriptionAsync(organization.GatewaySubscriptionId, Arg.Any<SubscriptionGetOptions>()).Returns(subscription);
        stripeAdapter.ListSubscriptionSchedulesAsync(Arg.Any<SubscriptionScheduleListOptions>())
            .Returns(new StripeList<SubscriptionSchedule>
            {
                Data =
                [
                    new SubscriptionSchedule
                    {
                        Id = scheduleId,
                        SubscriptionId = subscriptionId,
                        Status = StripeConstants.SubscriptionScheduleStatus.Active,
                        Phases =
                        [
                            new SubscriptionSchedulePhase
                            {
                                StartDate = startDate,
                                EndDate = endDate,
                                Items = [new SubscriptionSchedulePhaseItem { PriceId = "old-price", Quantity = 1 }]
                            },
                            new SubscriptionSchedulePhase
                            {
                                StartDate = endDate,
                                Items = [new SubscriptionSchedulePhaseItem { PriceId = "new-price", Quantity = 1 }]
                            }
                        ]
                    }
                ]
            });

        var offboardingSurveyResponse = new OffboardingSurveyResponse
        {
            UserId = userId,
            Reason = "too_expensive",
            Feedback = "Too pricey"
        };

        await sutProvider.Sut.CancelSubscription(organization, cancelImmediately: false, offboardingSurveyResponse);

        await stripeAdapter.Received(1).ReleaseSubscriptionScheduleAsync(scheduleId);
        await stripeAdapter.Received(1).UpdateSubscriptionAsync(subscriptionId,
            Arg.Is<SubscriptionUpdateOptions>(o =>
                o.CancelAtPeriodEnd == true &&
                o.CancellationDetails.Comment == "Too pricey" &&
                o.CancellationDetails.Feedback == "too_expensive" &&
                o.Metadata[StripeConstants.MetadataKeys.CancellingUserId] == userId.ToString() &&
                o.Metadata.ContainsKey(StripeConstants.MetadataKeys.CancelledDuringDeferredPriceIncrease)));

        await stripeAdapter.DidNotReceiveWithAnyArgs()
            .UpdateSubscriptionScheduleAsync(Arg.Any<string>(), Arg.Any<SubscriptionScheduleUpdateOptions>());
        await stripeAdapter.DidNotReceiveWithAnyArgs()
            .CancelSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionCancelOptions>());
    }

    [Theory, BitAutoData]
    public async Task CancelSubscription_CancelAtEndOfPeriod_NoSchedule_SetsCancelAtPeriodEnd(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        const string subscriptionId = "sub_1";

        var subscription = new Subscription
        {
            Id = subscriptionId,
            Status = "active",
            CustomerId = "cus_1"
        };

        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();
        stripeAdapter.GetSubscriptionAsync(organization.GatewaySubscriptionId, Arg.Any<SubscriptionGetOptions>()).Returns(subscription);
        stripeAdapter.ListSubscriptionSchedulesAsync(Arg.Any<SubscriptionScheduleListOptions>())
            .Returns(new StripeList<SubscriptionSchedule> { Data = [] });

        await sutProvider.Sut.CancelSubscription(organization, cancelImmediately: false);

        await stripeAdapter.DidNotReceiveWithAnyArgs()
            .UpdateSubscriptionScheduleAsync(Arg.Any<string>(), Arg.Any<SubscriptionScheduleUpdateOptions>());

        await stripeAdapter.Received(1).UpdateSubscriptionAsync(subscriptionId,
            Arg.Is<SubscriptionUpdateOptions>(o => o.CancelAtPeriodEnd == true));
    }

    [Theory, BitAutoData]
    public async Task CancelSubscription_AtPeriodEnd_ForeignSchedule_StampsKeyNotDeferredFlag(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var userId = Guid.NewGuid();
        var schedule = CreateHandMadeSchedule();
        var stripeAdapter = ArrangeCancelWithSchedule(organization, schedule, sutProvider, flagEnabled: true);

        await sutProvider.Sut.CancelSubscription(organization, cancelImmediately: false,
            new OffboardingSurveyResponse { UserId = userId, Reason = "other", Feedback = "feedback" });

        Received.InOrder(() =>
        {
            stripeAdapter.UpdateSubscriptionAsync(CancelSubscriptionId,
                Arg.Is<SubscriptionUpdateOptions>(o =>
                    o.CancelAtPeriodEnd == null &&
                    o.Metadata[StripeConstants.MetadataKeys.ReleasedManualScheduleId] == schedule.Id));
            stripeAdapter.ReleaseSubscriptionScheduleAsync(schedule.Id);
            stripeAdapter.UpdateSubscriptionAsync(CancelSubscriptionId,
                Arg.Is<SubscriptionUpdateOptions>(o =>
                    o.CancelAtPeriodEnd == true &&
                    o.Metadata[StripeConstants.MetadataKeys.ReleasedManualScheduleId] == schedule.Id &&
                    o.Metadata[StripeConstants.MetadataKeys.CancellingUserId] == userId.ToString() &&
                    !o.Metadata.ContainsKey(StripeConstants.MetadataKeys.CancelledDuringDeferredPriceIncrease)));
        });
    }

    [Theory, BitAutoData]
    public async Task CancelSubscription_AtPeriodEnd_UnrecognizedSchedule_StampsKeyNotDeferredFlag(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var schedule = CreateHandMadeSchedule();
        schedule.Metadata = new Dictionary<string, string>
        {
            [StripeConstants.MetadataKeys.ManagingSystem] = "some_future_system"
        };
        var stripeAdapter = ArrangeCancelWithSchedule(organization, schedule, sutProvider, flagEnabled: true);

        await sutProvider.Sut.CancelSubscription(organization, cancelImmediately: false);

        Received.InOrder(() =>
        {
            stripeAdapter.UpdateSubscriptionAsync(CancelSubscriptionId,
                Arg.Is<SubscriptionUpdateOptions>(o =>
                    o.CancelAtPeriodEnd == null &&
                    o.Metadata[StripeConstants.MetadataKeys.ReleasedManualScheduleId] == schedule.Id));
            stripeAdapter.ReleaseSubscriptionScheduleAsync(schedule.Id);
            stripeAdapter.UpdateSubscriptionAsync(CancelSubscriptionId,
                Arg.Is<SubscriptionUpdateOptions>(o =>
                    o.CancelAtPeriodEnd == true &&
                    o.Metadata[StripeConstants.MetadataKeys.ReleasedManualScheduleId] == schedule.Id &&
                    !o.Metadata.ContainsKey(StripeConstants.MetadataKeys.CancelledDuringDeferredPriceIncrease)));
        });
    }

    [Theory, BitAutoData]
    public async Task CancelSubscription_AtPeriodEnd_OwnSchedule_StampsDeferredFlagOnly(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var schedule = CreateHandMadeSchedule();
        schedule.Metadata = new Dictionary<string, string>
        {
            [StripeConstants.MetadataKeys.ManagingSystem] = StripeConstants.ManagingSystems.BusinessPriceIncrease
        };
        var stripeAdapter = ArrangeCancelWithSchedule(organization, schedule, sutProvider, flagEnabled: true);

        await sutProvider.Sut.CancelSubscription(organization, cancelImmediately: false);

        await stripeAdapter.Received(1).ReleaseSubscriptionScheduleAsync(schedule.Id);
        await stripeAdapter.Received(1).UpdateSubscriptionAsync(CancelSubscriptionId,
            Arg.Is<SubscriptionUpdateOptions>(o =>
                o.Metadata[StripeConstants.MetadataKeys.CancelledDuringDeferredPriceIncrease] == "true" &&
                !o.Metadata.ContainsKey(StripeConstants.MetadataKeys.ReleasedManualScheduleId)));
        await stripeAdapter.Received(1).UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>());
    }

    [Theory, BitAutoData]
    public async Task CancelSubscription_Immediately_ForeignSchedule_NoSurvey_StampsKeyBeforeCancel(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var schedule = CreateHandMadeSchedule();
        var stripeAdapter = ArrangeCancelWithSchedule(organization, schedule, sutProvider, flagEnabled: true);

        await sutProvider.Sut.CancelSubscription(organization, cancelImmediately: true);

        var priceIncreaseScheduler = sutProvider.GetDependency<IPriceIncreaseScheduler>();
        Received.InOrder(() =>
        {
            stripeAdapter.UpdateSubscriptionAsync(CancelSubscriptionId,
                Arg.Is<SubscriptionUpdateOptions>(o =>
                    o.Metadata.Count == 1 &&
                    o.Metadata[StripeConstants.MetadataKeys.ReleasedManualScheduleId] == schedule.Id));
            priceIncreaseScheduler.Release("cus_1", CancelSubscriptionId);
            stripeAdapter.CancelSubscriptionAsync(CancelSubscriptionId, Arg.Any<SubscriptionCancelOptions>());
        });
    }

    [Theory, BitAutoData]
    public async Task CancelSubscription_Immediately_ForeignSchedule_WithSurvey_StampsKeyAndCancellingUser(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var userId = Guid.NewGuid();
        var schedule = CreateHandMadeSchedule();
        var stripeAdapter = ArrangeCancelWithSchedule(organization, schedule, sutProvider, flagEnabled: true);

        await sutProvider.Sut.CancelSubscription(organization, cancelImmediately: true,
            new OffboardingSurveyResponse { UserId = userId, Reason = "other", Feedback = "feedback" });

        var priceIncreaseScheduler = sutProvider.GetDependency<IPriceIncreaseScheduler>();
        Received.InOrder(() =>
        {
            stripeAdapter.UpdateSubscriptionAsync(CancelSubscriptionId,
                Arg.Is<SubscriptionUpdateOptions>(o =>
                    o.Metadata[StripeConstants.MetadataKeys.ReleasedManualScheduleId] == schedule.Id &&
                    o.Metadata[StripeConstants.MetadataKeys.CancellingUserId] == userId.ToString()));
            priceIncreaseScheduler.Release("cus_1", CancelSubscriptionId);
            stripeAdapter.CancelSubscriptionAsync(CancelSubscriptionId, Arg.Any<SubscriptionCancelOptions>());
        });
    }

    [Theory]
    [BitAutoData(false)]
    [BitAutoData(true)]
    public async Task CancelSubscription_FlagOff_ForeignSchedule_NoKey(
        bool cancelImmediately,
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var schedule = CreateHandMadeSchedule();
        var stripeAdapter = ArrangeCancelWithSchedule(organization, schedule, sutProvider, flagEnabled: false);

        await sutProvider.Sut.CancelSubscription(organization, cancelImmediately);

        await stripeAdapter.DidNotReceive().UpdateSubscriptionAsync(Arg.Any<string>(),
            Arg.Is<SubscriptionUpdateOptions>(o =>
                o.Metadata != null &&
                o.Metadata.ContainsKey(StripeConstants.MetadataKeys.ReleasedManualScheduleId)));
        await AssertScheduleReleased(cancelImmediately, schedule, stripeAdapter, sutProvider);
    }

    [Theory]
    [BitAutoData(false)]
    [BitAutoData(true)]
    public async Task CancelSubscription_User_ForeignSchedule_NoKey(
        bool cancelImmediately,
        User user,
        SutProvider<SubscriberService> sutProvider)
    {
        var schedule = CreateHandMadeSchedule();
        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();
        stripeAdapter.GetSubscriptionAsync(user.GatewaySubscriptionId, Arg.Any<SubscriptionGetOptions>())
            .Returns(new Subscription
            {
                Id = CancelSubscriptionId,
                Status = "active",
                CustomerId = "cus_1",
                Metadata = new Dictionary<string, string> { { "userId", user.Id.ToString() } }
            });
        stripeAdapter.ListSubscriptionSchedulesAsync(Arg.Any<SubscriptionScheduleListOptions>())
            .Returns(new StripeList<SubscriptionSchedule> { Data = [schedule] });
        sutProvider.GetDependency<IFeatureService>()
            .IsEnabled(FeatureFlagKeys.PM41286_BlockSelfServeOnManualSchedules).Returns(true);

        await sutProvider.Sut.CancelSubscription(user, cancelImmediately);

        await stripeAdapter.DidNotReceive().UpdateSubscriptionAsync(Arg.Any<string>(),
            Arg.Is<SubscriptionUpdateOptions>(o =>
                o.Metadata != null &&
                o.Metadata.ContainsKey(StripeConstants.MetadataKeys.ReleasedManualScheduleId)));
        await AssertScheduleReleased(cancelImmediately, schedule, stripeAdapter, sutProvider);
    }

    private const string CancelSubscriptionId = "sub_1";

    private static async Task AssertScheduleReleased(
        bool cancelImmediately,
        SubscriptionSchedule schedule,
        IStripeAdapter stripeAdapter,
        SutProvider<SubscriberService> sutProvider)
    {
        if (cancelImmediately)
        {
            await sutProvider.GetDependency<IPriceIncreaseScheduler>().Received(1).Release("cus_1", CancelSubscriptionId);
        }
        else
        {
            await stripeAdapter.Received(1).ReleaseSubscriptionScheduleAsync(schedule.Id);
        }
    }

    private static SubscriptionSchedule CreateHandMadeSchedule()
    {
        var startDate = DateTime.UtcNow;
        var endDate = startDate.AddYears(1);
        return new SubscriptionSchedule
        {
            Id = "sched_1",
            SubscriptionId = CancelSubscriptionId,
            Status = StripeConstants.SubscriptionScheduleStatus.Active,
            Phases =
            [
                new SubscriptionSchedulePhase
                {
                    StartDate = startDate,
                    EndDate = endDate,
                    Items = [new SubscriptionSchedulePhaseItem { PriceId = "old-price", Quantity = 1 }]
                },
                new SubscriptionSchedulePhase
                {
                    StartDate = endDate,
                    Items = [new SubscriptionSchedulePhaseItem { PriceId = "new-price", Quantity = 1 }]
                }
            ]
        };
    }

    private static IStripeAdapter ArrangeCancelWithSchedule(
        Organization organization,
        SubscriptionSchedule schedule,
        SutProvider<SubscriberService> sutProvider,
        bool flagEnabled)
    {
        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();
        stripeAdapter.GetSubscriptionAsync(organization.GatewaySubscriptionId, Arg.Any<SubscriptionGetOptions>())
            .Returns(new Subscription
            {
                Id = CancelSubscriptionId,
                Status = "active",
                CustomerId = "cus_1",
                Metadata = new Dictionary<string, string> { { "organizationId", organization.Id.ToString() } }
            });
        stripeAdapter.ListSubscriptionSchedulesAsync(Arg.Any<SubscriptionScheduleListOptions>())
            .Returns(new StripeList<SubscriptionSchedule> { Data = [schedule] });
        sutProvider.GetDependency<IFeatureService>()
            .IsEnabled(FeatureFlagKeys.PM41286_BlockSelfServeOnManualSchedules).Returns(flagEnabled);
        return stripeAdapter;
    }

    #endregion

    #region GetCustomer

    [Theory, BitAutoData]
    public async Task GetCustomer_NullSubscriber_ThrowsArgumentNullException(
        SutProvider<SubscriberService> sutProvider)
        => await Assert.ThrowsAsync<ArgumentNullException>(
            async () => await sutProvider.Sut.GetCustomer(null));

    [Theory, BitAutoData]
    public async Task GetCustomer_NoGatewayCustomerId_ReturnsNull(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        organization.GatewayCustomerId = null;

        var customer = await sutProvider.Sut.GetCustomer(organization);

        Assert.Null(customer);
    }

    [Theory, BitAutoData]
    public async Task GetCustomer_NoCustomer_ReturnsNull(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        sutProvider.GetDependency<IStripeAdapter>()
            .GetCustomerAsync(organization.GatewayCustomerId)
            .ReturnsNull();

        var customer = await sutProvider.Sut.GetCustomer(organization);

        Assert.Null(customer);
    }

    [Theory, BitAutoData]
    public async Task GetCustomer_StripeException_ReturnsNull(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        sutProvider.GetDependency<IStripeAdapter>()
            .GetCustomerAsync(organization.GatewayCustomerId)
            .ThrowsAsync<StripeException>();

        var customer = await sutProvider.Sut.GetCustomer(organization);

        Assert.Null(customer);
    }

    [Theory, BitAutoData]
    public async Task GetCustomer_Succeeds(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var customer = new Customer();

        sutProvider.GetDependency<IStripeAdapter>()
            .GetCustomerAsync(organization.GatewayCustomerId)
            .Returns(customer);

        var gotCustomer = await sutProvider.Sut.GetCustomer(organization);

        Assert.Equivalent(customer, gotCustomer);
    }

    #endregion

    #region GetCustomerOrThrow

    [Theory, BitAutoData]
    public async Task GetCustomerOrThrow_NullSubscriber_ThrowsArgumentNullException(
        SutProvider<SubscriberService> sutProvider)
        => await Assert.ThrowsAsync<ArgumentNullException>(
            async () => await sutProvider.Sut.GetCustomerOrThrow(null));

    [Theory, BitAutoData]
    public async Task GetCustomerOrThrow_NoGatewayCustomerId_ThrowsBillingException(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        organization.GatewayCustomerId = null;

        await ThrowsBillingExceptionAsync(async () => await sutProvider.Sut.GetCustomerOrThrow(organization));
    }

    [Theory, BitAutoData]
    public async Task GetCustomerOrThrow_NoCustomer_ThrowsBillingException(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        sutProvider.GetDependency<IStripeAdapter>()
            .GetCustomerAsync(organization.GatewayCustomerId)
            .ReturnsNull();

        await ThrowsBillingExceptionAsync(async () => await sutProvider.Sut.GetCustomerOrThrow(organization));
    }

    [Theory, BitAutoData]
    public async Task GetCustomerOrThrow_StripeException_ThrowsBillingException(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var stripeException = new StripeException();

        sutProvider.GetDependency<IStripeAdapter>()
            .GetCustomerAsync(organization.GatewayCustomerId)
            .ThrowsAsync(stripeException);

        await ThrowsBillingExceptionAsync(
            async () => await sutProvider.Sut.GetCustomerOrThrow(organization),
            message: "An error occurred while trying to retrieve a Stripe customer",
            innerException: stripeException);
    }

    [Theory, BitAutoData]
    public async Task GetCustomerOrThrow_Succeeds(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var customer = new Customer();

        sutProvider.GetDependency<IStripeAdapter>()
            .GetCustomerAsync(organization.GatewayCustomerId)
            .Returns(customer);

        var gotCustomer = await sutProvider.Sut.GetCustomerOrThrow(organization);

        Assert.Equivalent(customer, gotCustomer);
    }

    #endregion

    #region GetPaymentSource

    [Theory, BitAutoData]
    public async Task GetPaymentSource_NullSubscriber_ThrowsArgumentNullException(
        SutProvider<SubscriberService> sutProvider) =>
        await Assert.ThrowsAsync<ArgumentNullException>(() => sutProvider.Sut.GetPaymentSource(null));

    [Theory, BitAutoData]
    public async Task GetPaymentSource_Braintree_NoDefaultPaymentMethod_ReturnsNull(
        Provider provider,
        SutProvider<SubscriberService> sutProvider)
    {
        const string braintreeCustomerId = "braintree_customer_id";

        var customer = new Customer
        {
            Id = provider.GatewayCustomerId,
            Metadata = new Dictionary<string, string>
            {
                [Core.Billing.Utilities.BraintreeCustomerIdKey] = braintreeCustomerId
            }
        };

        sutProvider.GetDependency<IStripeAdapter>().GetCustomerAsync(provider.GatewayCustomerId,
                Arg.Is<CustomerGetOptions>(
                    options => options.Expand.Contains("default_source") &&
                               options.Expand.Contains("invoice_settings.default_payment_method")))
            .Returns(customer);

        var (_, customerGateway, _) = SetupBraintree(sutProvider.GetDependency<IBraintreeGateway>());

        var braintreeCustomer = Substitute.For<Braintree.Customer>();

        braintreeCustomer.Id.Returns(braintreeCustomerId);

        braintreeCustomer.PaymentMethods.Returns([]);

        customerGateway.FindAsync(braintreeCustomerId).Returns(braintreeCustomer);

        var paymentMethod = await sutProvider.Sut.GetPaymentSource(provider);

        Assert.Null(paymentMethod);
    }

    [Theory, BitAutoData]
    public async Task GetPaymentSource_Braintree_PayPalAccount_Succeeds(
        Provider provider,
        SutProvider<SubscriberService> sutProvider)
    {
        const string braintreeCustomerId = "braintree_customer_id";

        var customer = new Customer
        {
            Id = provider.GatewayCustomerId,
            Metadata = new Dictionary<string, string>
            {
                [Core.Billing.Utilities.BraintreeCustomerIdKey] = braintreeCustomerId
            }
        };

        sutProvider.GetDependency<IStripeAdapter>().GetCustomerAsync(provider.GatewayCustomerId,
                Arg.Is<CustomerGetOptions>(
                    options => options.Expand.Contains("default_source") &&
                               options.Expand.Contains("invoice_settings.default_payment_method")))
            .Returns(customer);

        var (_, customerGateway, _) = SetupBraintree(sutProvider.GetDependency<IBraintreeGateway>());

        var braintreeCustomer = Substitute.For<Braintree.Customer>();

        braintreeCustomer.Id.Returns(braintreeCustomerId);

        var payPalAccount = Substitute.For<PayPalAccount>();

        payPalAccount.IsDefault.Returns(true);

        payPalAccount.Email.Returns("a@example.com");

        braintreeCustomer.PaymentMethods.Returns([payPalAccount]);

        customerGateway.FindAsync(braintreeCustomerId).Returns(braintreeCustomer);

        var paymentMethod = await sutProvider.Sut.GetPaymentSource(provider);

        Assert.Equal(PaymentMethodType.PayPal, paymentMethod.Type);
        Assert.Equal("a@example.com", paymentMethod.Description);
        Assert.False(paymentMethod.NeedsVerification);
    }

    // TODO: Determine if we need to test Braintree.CreditCard

    // TODO: Determine if we need to test Braintree.UsBankAccount

    [Theory, BitAutoData]
    public async Task GetPaymentSource_Stripe_BankAccountPaymentMethod_Succeeds(
        Provider provider,
        SutProvider<SubscriberService> sutProvider)
    {
        var customer = new Customer
        {
            InvoiceSettings = new CustomerInvoiceSettings
            {
                DefaultPaymentMethod = new PaymentMethod
                {
                    Type = StripeConstants.PaymentMethodTypes.USBankAccount,
                    UsBankAccount = new PaymentMethodUsBankAccount
                    {
                        BankName = "Chase",
                        Last4 = "9999"
                    }
                }
            }
        };

        sutProvider.GetDependency<IStripeAdapter>().GetCustomerAsync(provider.GatewayCustomerId,
                Arg.Is<CustomerGetOptions>(
                    options => options.Expand.Contains("default_source") &&
                               options.Expand.Contains("invoice_settings.default_payment_method")))
            .Returns(customer);

        var paymentMethod = await sutProvider.Sut.GetPaymentSource(provider);

        Assert.Equal(PaymentMethodType.BankAccount, paymentMethod.Type);
        Assert.Equal("Chase, *9999", paymentMethod.Description);
        Assert.False(paymentMethod.NeedsVerification);
    }

    [Theory, BitAutoData]
    public async Task GetPaymentSource_Stripe_CardPaymentMethod_Succeeds(
        Provider provider,
        SutProvider<SubscriberService> sutProvider)
    {
        var customer = new Customer
        {
            InvoiceSettings = new CustomerInvoiceSettings
            {
                DefaultPaymentMethod = new PaymentMethod
                {
                    Type = StripeConstants.PaymentMethodTypes.Card,
                    Card = new PaymentMethodCard
                    {
                        Brand = "Visa",
                        Last4 = "9999",
                        ExpMonth = 9,
                        ExpYear = 2028
                    }
                }
            }
        };

        sutProvider.GetDependency<IStripeAdapter>().GetCustomerAsync(provider.GatewayCustomerId,
                Arg.Is<CustomerGetOptions>(
                    options => options.Expand.Contains("default_source") &&
                               options.Expand.Contains("invoice_settings.default_payment_method")))
            .Returns(customer);

        var paymentMethod = await sutProvider.Sut.GetPaymentSource(provider);

        Assert.Equal(PaymentMethodType.Card, paymentMethod.Type);
        Assert.Equal("VISA, *9999, 09/2028", paymentMethod.Description);
        Assert.False(paymentMethod.NeedsVerification);
    }

    [Theory, BitAutoData]
    public async Task GetPaymentSource_Stripe_SetupIntentForBankAccount_Succeeds(
        Provider provider,
        SutProvider<SubscriberService> sutProvider)
    {
        var customer = new Customer { Id = provider.GatewayCustomerId };

        sutProvider.GetDependency<IStripeAdapter>().GetCustomerAsync(provider.GatewayCustomerId,
                Arg.Is<CustomerGetOptions>(options => options.Expand.Contains("default_source") &&
                                                      options.Expand.Contains(
                                                          "invoice_settings.default_payment_method")))
            .Returns(customer);

        var setupIntent = new SetupIntent
        {
            Id = "setup_intent_id",
            Status = "requires_action",
            NextAction =
                new SetupIntentNextAction
                {
                    VerifyWithMicrodeposits = new SetupIntentNextActionVerifyWithMicrodeposits()
                },
            PaymentMethod = new PaymentMethod
            {
                UsBankAccount = new PaymentMethodUsBankAccount { BankName = "Chase", Last4 = "9999" }
            }
        };

        sutProvider.GetDependency<IStripeAdapter>().ListSetupIntentsAsync(
            Arg.Is<SetupIntentListOptions>(options =>
                options.Customer == customer.Id &&
                options.Expand.Contains("data.payment_method")))
            .Returns([setupIntent]);

        var paymentMethod = await sutProvider.Sut.GetPaymentSource(provider);

        Assert.Equal(PaymentMethodType.BankAccount, paymentMethod.Type);
        Assert.Equal("Chase, *9999", paymentMethod.Description);
        Assert.True(paymentMethod.NeedsVerification);
    }

    [Theory, BitAutoData]
    public async Task GetPaymentSource_Stripe_LegacyBankAccount_Succeeds(
        Provider provider,
        SutProvider<SubscriberService> sutProvider)
    {
        var customer = new Customer
        {
            DefaultSource = new BankAccount { Status = "verified", BankName = "Chase", Last4 = "9999" }
        };

        sutProvider.GetDependency<IStripeAdapter>().GetCustomerAsync(provider.GatewayCustomerId,
                Arg.Is<CustomerGetOptions>(options => options.Expand.Contains("default_source") &&
                                                      options.Expand.Contains(
                                                          "invoice_settings.default_payment_method")))
            .Returns(customer);

        var paymentMethod = await sutProvider.Sut.GetPaymentSource(provider);

        Assert.Equal(PaymentMethodType.BankAccount, paymentMethod.Type);
        Assert.Equal("Chase, *9999 - Verified", paymentMethod.Description);
        Assert.False(paymentMethod.NeedsVerification);
    }

    [Theory, BitAutoData]
    public async Task GetPaymentSource_Stripe_LegacyCard_Succeeds(
        Provider provider,
        SutProvider<SubscriberService> sutProvider)
    {
        var customer = new Customer
        {
            DefaultSource = new Card { Brand = "Visa", Last4 = "9999", ExpMonth = 9, ExpYear = 2028 }
        };

        sutProvider.GetDependency<IStripeAdapter>().GetCustomerAsync(provider.GatewayCustomerId,
                Arg.Is<CustomerGetOptions>(options => options.Expand.Contains("default_source") &&
                                                      options.Expand.Contains(
                                                          "invoice_settings.default_payment_method")))
            .Returns(customer);

        var paymentMethod = await sutProvider.Sut.GetPaymentSource(provider);

        Assert.Equal(PaymentMethodType.Card, paymentMethod.Type);
        Assert.Equal("VISA, *9999, 09/2028", paymentMethod.Description);
        Assert.False(paymentMethod.NeedsVerification);
    }

    [Theory, BitAutoData]
    public async Task GetPaymentSource_Stripe_LegacySourceCard_Succeeds(
        Provider provider,
        SutProvider<SubscriberService> sutProvider)
    {
        var customer = new Customer
        {
            DefaultSource = new Source
            {
                Card = new SourceCard
                {
                    Brand = "Visa",
                    Last4 = "9999",
                    ExpMonth = 9,
                    ExpYear = 2028
                }
            }
        };

        sutProvider.GetDependency<IStripeAdapter>().GetCustomerAsync(provider.GatewayCustomerId,
                Arg.Is<CustomerGetOptions>(
                    options => options.Expand.Contains("default_source") &&
                               options.Expand.Contains("invoice_settings.default_payment_method")))
            .Returns(customer);

        var paymentMethod = await sutProvider.Sut.GetPaymentSource(provider);

        Assert.Equal(PaymentMethodType.Card, paymentMethod.Type);
        Assert.Equal("VISA, *9999, 09/2028", paymentMethod.Description);
        Assert.False(paymentMethod.NeedsVerification);
    }

    #endregion

    #region GetSubscription
    [Theory, BitAutoData]
    public async Task GetSubscription_NullSubscriber_ThrowsArgumentNullException(
        SutProvider<SubscriberService> sutProvider)
        => await Assert.ThrowsAsync<ArgumentNullException>(
            async () => await sutProvider.Sut.GetSubscription(null));

    [Theory, BitAutoData]
    public async Task GetSubscription_NoGatewaySubscriptionId_ReturnsNull(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        organization.GatewaySubscriptionId = null;

        var subscription = await sutProvider.Sut.GetSubscription(organization);

        Assert.Null(subscription);
    }

    [Theory, BitAutoData]
    public async Task GetSubscription_NoSubscription_ReturnsNull(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        sutProvider.GetDependency<IStripeAdapter>()
            .GetSubscriptionAsync(organization.GatewaySubscriptionId)
            .ReturnsNull();

        var subscription = await sutProvider.Sut.GetSubscription(organization);

        Assert.Null(subscription);
    }

    [Theory, BitAutoData]
    public async Task GetSubscription_StripeException_ReturnsNull(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        sutProvider.GetDependency<IStripeAdapter>()
            .GetSubscriptionAsync(organization.GatewaySubscriptionId)
            .ThrowsAsync<StripeException>();

        var subscription = await sutProvider.Sut.GetSubscription(organization);

        Assert.Null(subscription);
    }

    [Theory, BitAutoData]
    public async Task GetSubscription_Succeeds(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var subscription = new Subscription();

        sutProvider.GetDependency<IStripeAdapter>()
            .GetSubscriptionAsync(organization.GatewaySubscriptionId, Arg.Any<SubscriptionGetOptions>())
            .Returns(subscription);

        var gotSubscription = await sutProvider.Sut.GetSubscription(organization);

        Assert.Equivalent(subscription, gotSubscription);
    }
    #endregion

    #region GetSubscriptionOrThrow
    [Theory, BitAutoData]
    public async Task GetSubscriptionOrThrow_NullSubscriber_ThrowsArgumentNullException(
        SutProvider<SubscriberService> sutProvider)
        => await Assert.ThrowsAsync<ArgumentNullException>(
            async () => await sutProvider.Sut.GetSubscriptionOrThrow(null));

    [Theory, BitAutoData]
    public async Task GetSubscriptionOrThrow_NoGatewaySubscriptionId_ThrowsBillingException(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        organization.GatewaySubscriptionId = null;

        await ThrowsBillingExceptionAsync(async () => await sutProvider.Sut.GetSubscriptionOrThrow(organization));
    }

    [Theory, BitAutoData]
    public async Task GetSubscriptionOrThrow_NoSubscription_ThrowsBillingException(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        sutProvider.GetDependency<IStripeAdapter>()
            .GetSubscriptionAsync(organization.GatewaySubscriptionId)
            .ReturnsNull();

        await ThrowsBillingExceptionAsync(async () => await sutProvider.Sut.GetSubscriptionOrThrow(organization));
    }

    [Theory, BitAutoData]
    public async Task GetSubscriptionOrThrow_StripeException_ThrowsBillingException(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var stripeException = new StripeException();

        sutProvider.GetDependency<IStripeAdapter>()
            .GetSubscriptionAsync(organization.GatewaySubscriptionId)
            .ThrowsAsync(stripeException);

        await ThrowsBillingExceptionAsync(
            async () => await sutProvider.Sut.GetSubscriptionOrThrow(organization),
            message: "An error occurred while trying to retrieve a Stripe subscription",
            innerException: stripeException);
    }

    [Theory, BitAutoData]
    public async Task GetSubscriptionOrThrow_Succeeds(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var subscription = new Subscription();

        sutProvider.GetDependency<IStripeAdapter>()
            .GetSubscriptionAsync(organization.GatewaySubscriptionId, Arg.Any<SubscriptionGetOptions>())
            .Returns(subscription);

        var gotSubscription = await sutProvider.Sut.GetSubscriptionOrThrow(organization);

        Assert.Equivalent(subscription, gotSubscription);
    }
    #endregion

    #region RemovePaymentMethod
    [Theory, BitAutoData]
    public async Task RemovePaymentMethod_NullSubscriber_ThrowsArgumentNullException(
        SutProvider<SubscriberService> sutProvider) =>
        await Assert.ThrowsAsync<ArgumentNullException>(() => sutProvider.Sut.RemovePaymentSource(null));

    [Theory, BitAutoData]
    public async Task RemovePaymentMethod_Braintree_NoCustomer_ThrowsBillingException(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        const string braintreeCustomerId = "1";

        var stripeCustomer = new Customer
        {
            Metadata = new Dictionary<string, string>
            {
                { "btCustomerId", braintreeCustomerId }
            }
        };

        sutProvider.GetDependency<IStripeAdapter>()
            .GetCustomerAsync(organization.GatewayCustomerId, Arg.Any<CustomerGetOptions>())
            .Returns(stripeCustomer);

        var (braintreeGateway, customerGateway, paymentMethodGateway) = SetupBraintree(sutProvider.GetDependency<IBraintreeGateway>());

        customerGateway.FindAsync(braintreeCustomerId).ReturnsNull();

        braintreeGateway.Customer.Returns(customerGateway);

        await ThrowsBillingExceptionAsync(() => sutProvider.Sut.RemovePaymentSource(organization));

        await customerGateway.Received(1).FindAsync(braintreeCustomerId);

        await customerGateway.DidNotReceiveWithAnyArgs()
            .UpdateAsync(Arg.Any<string>(), Arg.Any<CustomerRequest>());

        await paymentMethodGateway.DidNotReceiveWithAnyArgs().DeleteAsync(Arg.Any<string>());
    }

    [Theory, BitAutoData]
    public async Task RemovePaymentMethod_Braintree_NoPaymentMethod_NoOp(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        const string braintreeCustomerId = "1";

        var stripeCustomer = new Customer
        {
            Metadata = new Dictionary<string, string>
            {
                { "btCustomerId", braintreeCustomerId }
            }
        };

        sutProvider.GetDependency<IStripeAdapter>()
            .GetCustomerAsync(organization.GatewayCustomerId, Arg.Any<CustomerGetOptions>())
            .Returns(stripeCustomer);

        var (_, customerGateway, paymentMethodGateway) = SetupBraintree(sutProvider.GetDependency<IBraintreeGateway>());

        var braintreeCustomer = Substitute.For<Braintree.Customer>();

        braintreeCustomer.PaymentMethods.Returns([]);

        customerGateway.FindAsync(braintreeCustomerId).Returns(braintreeCustomer);

        await sutProvider.Sut.RemovePaymentSource(organization);

        await customerGateway.Received(1).FindAsync(braintreeCustomerId);

        await customerGateway.DidNotReceiveWithAnyArgs().UpdateAsync(Arg.Any<string>(), Arg.Any<CustomerRequest>());

        await paymentMethodGateway.DidNotReceiveWithAnyArgs().DeleteAsync(Arg.Any<string>());
    }

    [Theory, BitAutoData]
    public async Task RemovePaymentMethod_Braintree_CustomerUpdateFails_ThrowsBillingException(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        const string braintreeCustomerId = "1";
        const string braintreePaymentMethodToken = "TOKEN";

        var stripeCustomer = new Customer
        {
            Metadata = new Dictionary<string, string>
            {
                { "btCustomerId", braintreeCustomerId }
            }
        };

        sutProvider.GetDependency<IStripeAdapter>()
            .GetCustomerAsync(organization.GatewayCustomerId, Arg.Any<CustomerGetOptions>())
            .Returns(stripeCustomer);

        var (_, customerGateway, paymentMethodGateway) = SetupBraintree(sutProvider.GetDependency<IBraintreeGateway>());

        var braintreeCustomer = Substitute.For<Braintree.Customer>();

        var paymentMethod = Substitute.For<Braintree.PaymentMethod>();
        paymentMethod.Token.Returns(braintreePaymentMethodToken);
        paymentMethod.IsDefault.Returns(true);

        braintreeCustomer.PaymentMethods.Returns([
            paymentMethod
        ]);

        customerGateway.FindAsync(braintreeCustomerId).Returns(braintreeCustomer);

        var updateBraintreeCustomerResult = Substitute.For<Result<Braintree.Customer>>();
        updateBraintreeCustomerResult.IsSuccess().Returns(false);

        customerGateway.UpdateAsync(
                braintreeCustomerId,
                Arg.Is<CustomerRequest>(request => request.DefaultPaymentMethodToken == null))
            .Returns(updateBraintreeCustomerResult);

        await ThrowsBillingExceptionAsync(() => sutProvider.Sut.RemovePaymentSource(organization));

        await customerGateway.Received(1).FindAsync(braintreeCustomerId);

        await customerGateway.Received(1).UpdateAsync(braintreeCustomerId, Arg.Is<CustomerRequest>(request =>
            request.DefaultPaymentMethodToken == null));

        await paymentMethodGateway.DidNotReceiveWithAnyArgs().DeleteAsync(paymentMethod.Token);

        await customerGateway.DidNotReceive().UpdateAsync(braintreeCustomerId, Arg.Is<CustomerRequest>(request =>
            request.DefaultPaymentMethodToken == paymentMethod.Token));
    }

    [Theory, BitAutoData]
    public async Task RemovePaymentMethod_Braintree_PaymentMethodDeleteFails_RollBack_ThrowsBillingException(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        const string braintreeCustomerId = "1";
        const string braintreePaymentMethodToken = "TOKEN";

        var stripeCustomer = new Customer
        {
            Metadata = new Dictionary<string, string>
            {
                { "btCustomerId", braintreeCustomerId }
            }
        };

        sutProvider.GetDependency<IStripeAdapter>()
            .GetCustomerAsync(organization.GatewayCustomerId, Arg.Any<CustomerGetOptions>())
            .Returns(stripeCustomer);

        var (_, customerGateway, paymentMethodGateway) = SetupBraintree(sutProvider.GetDependency<IBraintreeGateway>());

        var braintreeCustomer = Substitute.For<Braintree.Customer>();

        var paymentMethod = Substitute.For<Braintree.PaymentMethod>();
        paymentMethod.Token.Returns(braintreePaymentMethodToken);
        paymentMethod.IsDefault.Returns(true);

        braintreeCustomer.PaymentMethods.Returns([
            paymentMethod
        ]);

        customerGateway.FindAsync(braintreeCustomerId).Returns(braintreeCustomer);

        var updateBraintreeCustomerResult = Substitute.For<Result<Braintree.Customer>>();
        updateBraintreeCustomerResult.IsSuccess().Returns(true);

        customerGateway.UpdateAsync(braintreeCustomerId, Arg.Any<CustomerRequest>())
            .Returns(updateBraintreeCustomerResult);

        var deleteBraintreePaymentMethodResult = Substitute.For<Result<Braintree.PaymentMethod>>();
        deleteBraintreePaymentMethodResult.IsSuccess().Returns(false);

        paymentMethodGateway.DeleteAsync(paymentMethod.Token).Returns(deleteBraintreePaymentMethodResult);

        await ThrowsBillingExceptionAsync(() => sutProvider.Sut.RemovePaymentSource(organization));

        await customerGateway.Received(1).FindAsync(braintreeCustomerId);

        await customerGateway.Received(1).UpdateAsync(braintreeCustomerId, Arg.Is<CustomerRequest>(request =>
            request.DefaultPaymentMethodToken == null));

        await paymentMethodGateway.Received(1).DeleteAsync(paymentMethod.Token);

        await customerGateway.Received(1).UpdateAsync(braintreeCustomerId, Arg.Is<CustomerRequest>(request =>
            request.DefaultPaymentMethodToken == paymentMethod.Token));
    }

    [Theory, BitAutoData]
    public async Task RemovePaymentMethod_Stripe_Legacy_RemovesSources(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        const string bankAccountId = "bank_account_id";
        const string cardId = "card_id";

        var sources = new List<IPaymentSource>
        {
            new BankAccount { Id = bankAccountId }, new Card { Id = cardId }
        };

        var stripeCustomer = new Customer { Sources = new StripeList<IPaymentSource> { Data = sources } };

        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();

        stripeAdapter
            .GetCustomerAsync(organization.GatewayCustomerId, Arg.Any<CustomerGetOptions>())
            .Returns(stripeCustomer);

        stripeAdapter
            .ListPaymentMethodsAutoPagingAsync(Arg.Any<PaymentMethodListOptions>())
            .Returns(GetPaymentMethodsAsync(new List<PaymentMethod>()));

        await sutProvider.Sut.RemovePaymentSource(organization);

        await stripeAdapter.Received(1).DeleteBankAccountAsync(stripeCustomer.Id, bankAccountId);

        await stripeAdapter.Received(1).DeleteCardAsync(stripeCustomer.Id, cardId);

        await stripeAdapter.DidNotReceiveWithAnyArgs()
            .DetachPaymentMethodAsync(Arg.Any<string>(), Arg.Any<PaymentMethodDetachOptions>());
    }

    [Theory, BitAutoData]
    public async Task RemovePaymentMethod_Stripe_DetachesPaymentMethods(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        const string bankAccountId = "bank_account_id";
        const string cardId = "card_id";

        var sources = new List<IPaymentSource>();

        var stripeCustomer = new Customer { Sources = new StripeList<IPaymentSource> { Data = sources } };

        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();

        stripeAdapter
            .GetCustomerAsync(organization.GatewayCustomerId, Arg.Any<CustomerGetOptions>())
            .Returns(stripeCustomer);

        stripeAdapter
            .ListPaymentMethodsAutoPagingAsync(Arg.Any<PaymentMethodListOptions>())
            .Returns(GetPaymentMethodsAsync(new List<PaymentMethod>
            {
                new ()
                {
                    Id = bankAccountId
                },
                new ()
                {
                    Id = cardId
                }
            }));

        await sutProvider.Sut.RemovePaymentSource(organization);

        await stripeAdapter.DidNotReceiveWithAnyArgs().DeleteBankAccountAsync(Arg.Any<string>(), Arg.Any<string>());

        await stripeAdapter.DidNotReceiveWithAnyArgs().DeleteCardAsync(Arg.Any<string>(), Arg.Any<string>());

        await stripeAdapter.Received(1)
            .DetachPaymentMethodAsync(bankAccountId);

        await stripeAdapter.Received(1)
            .DetachPaymentMethodAsync(cardId);
    }

    private static async IAsyncEnumerable<PaymentMethod> GetPaymentMethodsAsync(
        IEnumerable<PaymentMethod> paymentMethods)
    {
        foreach (var paymentMethod in paymentMethods)
        {
            yield return paymentMethod;
        }

        await Task.CompletedTask;
    }

    private static (IBraintreeGateway, ICustomerGateway, IPaymentMethodGateway) SetupBraintree(
        IBraintreeGateway braintreeGateway)
    {
        var customerGateway = Substitute.For<ICustomerGateway>();
        var paymentMethodGateway = Substitute.For<IPaymentMethodGateway>();

        braintreeGateway.Customer.Returns(customerGateway);
        braintreeGateway.PaymentMethod.Returns(paymentMethodGateway);

        return (braintreeGateway, customerGateway, paymentMethodGateway);
    }
    #endregion

    #region IsValidGatewayCustomerIdAsync

    [Theory, BitAutoData]
    public async Task IsValidGatewayCustomerIdAsync_NullSubscriber_ThrowsArgumentNullException(
        SutProvider<SubscriberService> sutProvider)
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            sutProvider.Sut.IsValidGatewayCustomerIdAsync(null));
    }

    [Theory, BitAutoData]
    public async Task IsValidGatewayCustomerIdAsync_NullGatewayCustomerId_ReturnsTrue(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        organization.GatewayCustomerId = null;

        var result = await sutProvider.Sut.IsValidGatewayCustomerIdAsync(organization);

        Assert.True(result);
        await sutProvider.GetDependency<IStripeAdapter>().DidNotReceiveWithAnyArgs()
            .GetCustomerAsync(Arg.Any<string>());
    }

    [Theory, BitAutoData]
    public async Task IsValidGatewayCustomerIdAsync_EmptyGatewayCustomerId_ReturnsTrue(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        organization.GatewayCustomerId = "";

        var result = await sutProvider.Sut.IsValidGatewayCustomerIdAsync(organization);

        Assert.True(result);
        await sutProvider.GetDependency<IStripeAdapter>().DidNotReceiveWithAnyArgs()
            .GetCustomerAsync(Arg.Any<string>());
    }

    [Theory, BitAutoData]
    public async Task IsValidGatewayCustomerIdAsync_ValidCustomerId_ReturnsTrue(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();
        stripeAdapter.GetCustomerAsync(organization.GatewayCustomerId).Returns(new Customer());

        var result = await sutProvider.Sut.IsValidGatewayCustomerIdAsync(organization);

        Assert.True(result);
        await stripeAdapter.Received(1).GetCustomerAsync(organization.GatewayCustomerId);
    }

    [Theory, BitAutoData]
    public async Task IsValidGatewayCustomerIdAsync_InvalidCustomerId_ReturnsFalse(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();
        var stripeException = new StripeException { StripeError = new StripeError { Code = "resource_missing" } };
        stripeAdapter.GetCustomerAsync(organization.GatewayCustomerId).Throws(stripeException);

        var result = await sutProvider.Sut.IsValidGatewayCustomerIdAsync(organization);

        Assert.False(result);
        await stripeAdapter.Received(1).GetCustomerAsync(organization.GatewayCustomerId);
    }

    #endregion

    #region IsValidGatewaySubscriptionIdAsync

    [Theory, BitAutoData]
    public async Task IsValidGatewaySubscriptionIdAsync_NullSubscriber_ThrowsArgumentNullException(
        SutProvider<SubscriberService> sutProvider)
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            sutProvider.Sut.IsValidGatewaySubscriptionIdAsync(null));
    }

    [Theory, BitAutoData]
    public async Task IsValidGatewaySubscriptionIdAsync_NullGatewaySubscriptionId_ReturnsTrue(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        organization.GatewaySubscriptionId = null;

        var result = await sutProvider.Sut.IsValidGatewaySubscriptionIdAsync(organization);

        Assert.True(result);
        await sutProvider.GetDependency<IStripeAdapter>().DidNotReceiveWithAnyArgs()
            .GetSubscriptionAsync(Arg.Any<string>());
    }

    [Theory, BitAutoData]
    public async Task IsValidGatewaySubscriptionIdAsync_EmptyGatewaySubscriptionId_ReturnsTrue(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        organization.GatewaySubscriptionId = "";

        var result = await sutProvider.Sut.IsValidGatewaySubscriptionIdAsync(organization);

        Assert.True(result);
        await sutProvider.GetDependency<IStripeAdapter>().DidNotReceiveWithAnyArgs()
            .GetSubscriptionAsync(Arg.Any<string>());
    }

    [Theory, BitAutoData]
    public async Task IsValidGatewaySubscriptionIdAsync_ValidSubscriptionId_ReturnsTrue(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();
        stripeAdapter.GetSubscriptionAsync(organization.GatewaySubscriptionId).Returns(new Subscription());

        var result = await sutProvider.Sut.IsValidGatewaySubscriptionIdAsync(organization);

        Assert.True(result);
        await stripeAdapter.Received(1).GetSubscriptionAsync(organization.GatewaySubscriptionId);
    }

    [Theory, BitAutoData]
    public async Task IsValidGatewaySubscriptionIdAsync_InvalidSubscriptionId_ReturnsFalse(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();
        var stripeException = new StripeException { StripeError = new StripeError { Code = "resource_missing" } };
        stripeAdapter.GetSubscriptionAsync(organization.GatewaySubscriptionId).Throws(stripeException);

        var result = await sutProvider.Sut.IsValidGatewaySubscriptionIdAsync(organization);

        Assert.False(result);
        await stripeAdapter.Received(1).GetSubscriptionAsync(organization.GatewaySubscriptionId);
    }

    #endregion

    [Theory, BitAutoData]
    public async Task ResumeFromUnpaidCancellationAsync_NoGatewaySubscriptionId_NoOp(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        organization.GatewaySubscriptionId = null;

        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();

        await sutProvider.Sut.ResumeFromUnpaidCancellationAsync(organization);

        await stripeAdapter
            .DidNotReceiveWithAnyArgs()
            .UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>());
    }

    [Theory, BitAutoData]
    public async Task ResumeFromUnpaidCancellationAsync_SubscriptionNull_NoOp(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();
        stripeAdapter
            .GetSubscriptionAsync(organization.GatewaySubscriptionId, Arg.Any<SubscriptionGetOptions>())
            .ReturnsNull();

        await sutProvider.Sut.ResumeFromUnpaidCancellationAsync(organization);

        await stripeAdapter
            .DidNotReceiveWithAnyArgs()
            .UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>());
    }

    [Theory, BitAutoData]
    public async Task ResumeFromUnpaidCancellationAsync_SubscriptionNotUnpaid_NoOp(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var subscription = new Subscription
        {
            Id = organization.GatewaySubscriptionId,
            Status = StripeConstants.SubscriptionStatus.Active,
            Metadata = new Dictionary<string, string>
            {
                { StripeConstants.MetadataKeys.CancellationOrigin, StripeConstants.CancellationOrigins.UnpaidSubscription }
            }
        };

        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();
        stripeAdapter
            .GetSubscriptionAsync(organization.GatewaySubscriptionId, Arg.Any<SubscriptionGetOptions>())
            .Returns(subscription);

        await sutProvider.Sut.ResumeFromUnpaidCancellationAsync(organization);

        await stripeAdapter
            .DidNotReceiveWithAnyArgs()
            .UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>());
    }

    [Theory, BitAutoData]
    public async Task ResumeFromUnpaidCancellationAsync_MetadataMissing_NoOp(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var subscription = new Subscription
        {
            Id = organization.GatewaySubscriptionId,
            Status = StripeConstants.SubscriptionStatus.Unpaid,
            Metadata = new Dictionary<string, string>()
        };

        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();
        stripeAdapter
            .GetSubscriptionAsync(organization.GatewaySubscriptionId, Arg.Any<SubscriptionGetOptions>())
            .Returns(subscription);

        await sutProvider.Sut.ResumeFromUnpaidCancellationAsync(organization);

        await stripeAdapter
            .DidNotReceiveWithAnyArgs()
            .UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>());
    }

    [Theory, BitAutoData]
    public async Task ResumeFromUnpaidCancellationAsync_WrongMetadataValue_NoOp(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var subscription = new Subscription
        {
            Id = organization.GatewaySubscriptionId,
            Status = StripeConstants.SubscriptionStatus.Unpaid,
            Metadata = new Dictionary<string, string>
            {
                { StripeConstants.MetadataKeys.CancellationOrigin, "some_other_origin" }
            }
        };

        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();
        stripeAdapter
            .GetSubscriptionAsync(organization.GatewaySubscriptionId, Arg.Any<SubscriptionGetOptions>())
            .Returns(subscription);

        await sutProvider.Sut.ResumeFromUnpaidCancellationAsync(organization);

        await stripeAdapter
            .DidNotReceiveWithAnyArgs()
            .UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>());
    }

    [Theory, BitAutoData]
    public async Task ResumeFromUnpaidCancellationAsync_UnpaidWithMatchingMetadata_ClearsCancellationAndMetadata(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var subscription = new Subscription
        {
            Id = organization.GatewaySubscriptionId,
            Status = StripeConstants.SubscriptionStatus.Unpaid,
            Metadata = new Dictionary<string, string>
            {
                { StripeConstants.MetadataKeys.CancellationOrigin, StripeConstants.CancellationOrigins.UnpaidSubscription }
            }
        };

        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();
        stripeAdapter
            .GetSubscriptionAsync(organization.GatewaySubscriptionId, Arg.Any<SubscriptionGetOptions>())
            .Returns(subscription);

        await sutProvider.Sut.ResumeFromUnpaidCancellationAsync(organization);

        await stripeAdapter.Received(1).UpdateSubscriptionAsync(
            organization.GatewaySubscriptionId,
            Arg.Is<SubscriptionUpdateOptions>(options =>
                options.CancelAtPeriodEnd == false &&
                options.Metadata != null &&
                options.Metadata.ContainsKey(StripeConstants.MetadataKeys.CancellationOrigin) &&
                options.Metadata[StripeConstants.MetadataKeys.CancellationOrigin] == string.Empty));

        // The subscription feeds ScheduleForSubscription, which reads Source.Coupon (moved under
        // Source by the 2025-09-30.clover refactor); expand through source.coupon or it's unexpanded.
        await stripeAdapter.Received(1).GetSubscriptionAsync(
            organization.GatewaySubscriptionId,
            Arg.Is<SubscriptionGetOptions>(options =>
                options.Expand.Contains("discounts.source.coupon") &&
                options.Expand.Contains("customer.discount.source.coupon")));
    }

    [Theory, BitAutoData]
    public async Task ScheduleUnpaidCancellationAsync_NoGatewaySubscriptionId_NoOp(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        organization.GatewaySubscriptionId = null;

        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();

        await sutProvider.Sut.ScheduleUnpaidCancellationAsync(organization);

        await stripeAdapter
            .DidNotReceiveWithAnyArgs()
            .UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>());
    }

    [Theory, BitAutoData]
    public async Task ScheduleUnpaidCancellationAsync_SubscriptionNull_NoOp(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();
        stripeAdapter
            .GetSubscriptionAsync(organization.GatewaySubscriptionId, Arg.Any<SubscriptionGetOptions>())
            .ReturnsNull();

        await sutProvider.Sut.ScheduleUnpaidCancellationAsync(organization);

        await stripeAdapter
            .DidNotReceiveWithAnyArgs()
            .UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>());
    }

    [Theory, BitAutoData]
    public async Task ScheduleUnpaidCancellationAsync_SubscriptionNotUnpaid_NoOp(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var subscription = new Subscription
        {
            Id = organization.GatewaySubscriptionId,
            Status = StripeConstants.SubscriptionStatus.Active
        };

        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();
        stripeAdapter
            .GetSubscriptionAsync(organization.GatewaySubscriptionId, Arg.Any<SubscriptionGetOptions>())
            .Returns(subscription);

        await sutProvider.Sut.ScheduleUnpaidCancellationAsync(organization);

        await stripeAdapter
            .DidNotReceiveWithAnyArgs()
            .UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>());
    }

    [Theory, BitAutoData]
    public async Task ScheduleUnpaidCancellationAsync_AlreadyHasCancelAt_NoOp(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var subscription = new Subscription
        {
            Id = organization.GatewaySubscriptionId,
            Status = StripeConstants.SubscriptionStatus.Unpaid,
            CancelAt = DateTime.UtcNow.AddDays(7)
        };

        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();
        stripeAdapter
            .GetSubscriptionAsync(organization.GatewaySubscriptionId, Arg.Any<SubscriptionGetOptions>())
            .Returns(subscription);

        await sutProvider.Sut.ScheduleUnpaidCancellationAsync(organization);

        await stripeAdapter
            .DidNotReceiveWithAnyArgs()
            .UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>());
    }

    [Theory, BitAutoData]
    public async Task ScheduleUnpaidCancellationAsync_AlreadyHasUnpaidOriginMetadata_NoOp(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var subscription = new Subscription
        {
            Id = organization.GatewaySubscriptionId,
            Status = StripeConstants.SubscriptionStatus.Unpaid,
            Metadata = new Dictionary<string, string>
            {
                { StripeConstants.MetadataKeys.CancellationOrigin, StripeConstants.CancellationOrigins.UnpaidSubscription }
            }
        };

        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();
        stripeAdapter
            .GetSubscriptionAsync(organization.GatewaySubscriptionId, Arg.Any<SubscriptionGetOptions>())
            .Returns(subscription);

        await sutProvider.Sut.ScheduleUnpaidCancellationAsync(organization);

        await stripeAdapter
            .DidNotReceiveWithAnyArgs()
            .UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>());
    }

    [Theory, BitAutoData]
    public async Task ScheduleUnpaidCancellationAsync_UnpaidAndUnscheduled_SchedulesCancellation(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var subscription = new Subscription
        {
            Id = organization.GatewaySubscriptionId,
            Status = StripeConstants.SubscriptionStatus.Unpaid,
            Metadata = new Dictionary<string, string>()
        };

        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();
        stripeAdapter
            .GetSubscriptionAsync(organization.GatewaySubscriptionId, Arg.Any<SubscriptionGetOptions>())
            .Returns(subscription);

        var before = DateTime.UtcNow.AddDays(7).AddMinutes(-1);

        await sutProvider.Sut.ScheduleUnpaidCancellationAsync(organization);

        var after = DateTime.UtcNow.AddDays(7).AddMinutes(1);

        await stripeAdapter.Received(1).UpdateSubscriptionAsync(
            organization.GatewaySubscriptionId,
            Arg.Is<SubscriptionUpdateOptions>(options =>
                ((DateTime?)options.CancelAt).HasValue &&
                (DateTime?)options.CancelAt > before &&
                (DateTime?)options.CancelAt < after &&
                options.Metadata != null &&
                options.Metadata.ContainsKey(StripeConstants.MetadataKeys.CancellationOrigin) &&
                options.Metadata[StripeConstants.MetadataKeys.CancellationOrigin] == StripeConstants.CancellationOrigins.UnpaidSubscription));
    }

    [Theory, BitAutoData]
    public async Task ScheduleUnpaidCancellationAsync_UnpaidAndUnscheduled_ReleasesScheduleBeforeUpdatingSubscription(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var subscription = new Subscription
        {
            Id = organization.GatewaySubscriptionId,
            CustomerId = "cus_1",
            Status = StripeConstants.SubscriptionStatus.Unpaid,
            Metadata = new Dictionary<string, string>()
        };

        sutProvider.GetDependency<IStripeAdapter>()
            .GetSubscriptionAsync(organization.GatewaySubscriptionId, Arg.Any<SubscriptionGetOptions>())
            .Returns(subscription);

        await sutProvider.Sut.ScheduleUnpaidCancellationAsync(organization);

        Received.InOrder(() =>
        {
            sutProvider.GetDependency<IPriceIncreaseScheduler>()
                .Release("cus_1", organization.GatewaySubscriptionId);
            sutProvider.GetDependency<IStripeAdapter>()
                .UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>());
        });
    }

    [Theory, BitAutoData]
    public async Task ResumeFromUnpaidCancellationAsync_UnpaidWithMatchingMetadata_SchedulesAfterClearing(
        Organization organization,
        SutProvider<SubscriberService> sutProvider)
    {
        var subscription = new Subscription
        {
            Id = organization.GatewaySubscriptionId,
            Status = StripeConstants.SubscriptionStatus.Unpaid,
            Metadata = new Dictionary<string, string>
            {
                { StripeConstants.MetadataKeys.CancellationOrigin, StripeConstants.CancellationOrigins.UnpaidSubscription }
            }
        };

        sutProvider.GetDependency<IStripeAdapter>()
            .GetSubscriptionAsync(organization.GatewaySubscriptionId, Arg.Any<SubscriptionGetOptions>())
            .Returns(subscription);

        await sutProvider.Sut.ResumeFromUnpaidCancellationAsync(organization);

        Received.InOrder(() =>
        {
            sutProvider.GetDependency<IStripeAdapter>()
                .UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>());
            sutProvider.GetDependency<IPriceIncreaseScheduler>()
                .ScheduleForSubscription(subscription, Arg.Any<OrganizationPriceIncreaseOptions>());
        });
    }
}
