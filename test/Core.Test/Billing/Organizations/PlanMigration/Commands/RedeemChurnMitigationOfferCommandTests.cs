using Bit.Core.AdminConsole.Entities;
using Bit.Core.Billing.Constants;
using Bit.Core.Billing.Organizations.PlanMigration.Commands;
using Bit.Core.Billing.Organizations.PlanMigration.Entities;
using Bit.Core.Billing.Organizations.PlanMigration.Enums;
using Bit.Core.Billing.Organizations.PlanMigration.Models;
using Bit.Core.Billing.Organizations.PlanMigration.Queries;
using Bit.Core.Billing.Organizations.PlanMigration.Repositories;
using Bit.Core.Billing.Services;
using Bit.Core.Billing.Subscriptions.Schedules;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Stripe;
using Xunit;

namespace Bit.Core.Test.Billing.Organizations.PlanMigration.Commands;

using static StripeConstants;

public class RedeemChurnMitigationOfferCommandTests
{
    private const string ChurnCouponCode = "churn-15-percent-once";

    private readonly IGetChurnMitigationOfferQuery _getOfferQuery =
        Substitute.For<IGetChurnMitigationOfferQuery>();
    private readonly IOrganizationPlanMigrationCohortAssignmentRepository _assignmentRepository =
        Substitute.For<IOrganizationPlanMigrationCohortAssignmentRepository>();
    private readonly IOrganizationPlanMigrationCohortRepository _cohortRepository =
        Substitute.For<IOrganizationPlanMigrationCohortRepository>();
    private readonly IStripeAdapter _stripeAdapter = Substitute.For<IStripeAdapter>();
    private readonly RedeemChurnMitigationOfferCommand _command;

    public RedeemChurnMitigationOfferCommandTests()
    {
        _command = new RedeemChurnMitigationOfferCommand(
            Substitute.For<ILogger<RedeemChurnMitigationOfferCommand>>(),
            _getOfferQuery,
            _assignmentRepository,
            _cohortRepository,
            _stripeAdapter);
    }

    [Fact]
    public async Task Run_QueryReturnsNullOnRevalidation_ReturnsFailure_StripeNotMutated_DbNotWritten()
    {
        var organization = CreateOrganization();
        _getOfferQuery.Run(organization).Returns((ChurnMitigationOfferResult?)null);

        var result = await _command.Run(organization);

        Assert.True(result.IsT1);
        Assert.Equal("Offer is no longer available.", result.AsT1.Response);

        await _stripeAdapter.DidNotReceive().UpdateSubscriptionScheduleAsync(
            Arg.Any<string>(), Arg.Any<SubscriptionScheduleUpdateOptions>());
        await _stripeAdapter.DidNotReceive().UpdateSubscriptionAsync(
            Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>());
        await _assignmentRepository.DidNotReceive().ReplaceAsync(
            Arg.Any<OrganizationPlanMigrationCohortAssignment>());
    }

    [Fact]
    public async Task Run_SubscriptionChangesBlocked_OfferQueryReturnsNothing_ReturnsFailure_WithoutStripeWrite()
    {
        // Real offer query: redeem relies on its re-validation to refuse a blocked organization.
        var subscriptionChangesBlockedQuery = Substitute.For<ISubscriptionChangesBlockedQuery>();
        var offerQuery = new GetChurnMitigationOfferQuery(
            new GetChurnOfferCohortMembershipQuery(_assignmentRepository, _cohortRepository),
            _stripeAdapter,
            subscriptionChangesBlockedQuery,
            Substitute.For<ILogger<GetChurnMitigationOfferQuery>>());
        var command = new RedeemChurnMitigationOfferCommand(
            Substitute.For<ILogger<RedeemChurnMitigationOfferCommand>>(),
            offerQuery,
            _assignmentRepository,
            _cohortRepository,
            _stripeAdapter);

        var organization = CreateOrganization();
        SetupChurnOnlyCohortAssignment(organization);
        _stripeAdapter.GetCouponAsync(ChurnCouponCode, Arg.Any<CouponGetOptions>())
            .Returns(new Coupon { Id = ChurnCouponCode, PercentOff = 15m, Duration = CouponDurations.Once, Valid = true });
        var subscription = CreateSubscription();
        SetupGetSubscription(organization, subscription);
        subscriptionChangesBlockedQuery.Run(organization, subscription).Returns(true);

        var result = await command.Run(organization);

        Assert.True(result.IsT1);
        Assert.Equal("Offer is no longer available.", result.AsT1.Response);
        await _stripeAdapter.DidNotReceive().UpdateSubscriptionAsync(
            Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>());
        await _stripeAdapter.DidNotReceive().UpdateSubscriptionScheduleAsync(
            Arg.Any<string>(), Arg.Any<SubscriptionScheduleUpdateOptions>());
    }

    [Fact]
    public async Task Run_MigrationCohort_AppendsCouponToPhase2_WritesAppliedDate_WithinTolerance()
    {
        var organization = CreateOrganization();
        SetupOfferEligible();
        var assignment = SetupMigrationCohortAssignment(organization);

        var subscription = CreateSubscription();
        SetupGetSubscription(organization, subscription);
        SetupActiveScheduleWithTwoPhases(subscription);

        var before = DateTime.UtcNow;

        var result = await _command.Run(organization);

        Assert.True(result.Success);

        await _stripeAdapter.Received(1).UpdateSubscriptionScheduleAsync(
            "sub_sched_123",
            Arg.Is<SubscriptionScheduleUpdateOptions>(opts =>
                opts.EndBehavior == SubscriptionScheduleEndBehavior.Release &&
                opts.Phases.Count == 2 &&
                opts.Phases[1].Discounts != null &&
                opts.Phases[1].Discounts.Any(d => d.Coupon == ChurnCouponCode)));

        await _assignmentRepository.Received(1).ReplaceAsync(
            Arg.Is<OrganizationPlanMigrationCohortAssignment>(a =>
                a.ChurnDiscountAppliedDate != null
                && a.ChurnDiscountAppliedDate >= before
                && a.ChurnDiscountAppliedDate <= DateTime.UtcNow.AddSeconds(1)));
    }

    [Fact]
    public async Task Run_ChurnOnlyCohort_SubscriptionDiscountMissingSourceCoupon_CarriesItByDiscountIdAndAppliesChurnCoupon()
    {
        // A pre-existing subscription discount can reference a coupon deleted in Stripe (null Source.Coupon).
        // The churn-only path reads subscription.Discounts and must not NRE on the unresolvable coupon --
        // it still carries that discount forward by its discount id (dropping it would delete a live
        // discount from Stripe on the wholesale replace) and writes the churn coupon alongside it.
        var organization = CreateOrganization();
        SetupOfferEligible();
        SetupChurnOnlyCohortAssignment(organization);

        var subscription = CreateSubscription();
        subscription.Discounts = [new Discount { Id = "di_deleted" }];
        SetupGetSubscription(organization, subscription);

        var result = await _command.Run(organization);

        Assert.True(result.Success);
        await _stripeAdapter.Received(1).UpdateSubscriptionAsync(
            subscription.Id,
            Arg.Is<SubscriptionUpdateOptions>(opts =>
                opts.Discounts.Count == 2 &&
                opts.Discounts[0].Discount == "di_deleted" &&
                opts.Discounts[1].Coupon == ChurnCouponCode));
    }

    [Fact]
    public async Task Run_MigrationCohort_PreservesPhase1AsIs()
    {
        var organization = CreateOrganization();
        SetupOfferEligible();
        SetupMigrationCohortAssignment(organization);

        var subscription = CreateSubscription(customerDiscount: new Discount
        {
            Source = new DiscountSource { Coupon = new Coupon { Id = "customer-level-coupon" } }
        });
        // The proactive discount is live on the subscription (phase 1 is the active phase), so it is
        // carried forward by discount id -- not re-emitted from the phase's recorded coupon id. The
        // customer coupon must not be injected onto the active phase.
        subscription.Discounts =
            [new Discount { Id = "di_proactive", Source = new DiscountSource { Coupon = new Coupon { Id = "proactive-coupon" } } }];
        SetupGetSubscription(organization, subscription);

        var phase1Start = DateTime.UtcNow.AddDays(-90);
        var phase1End = DateTime.UtcNow.AddDays(180);
        var phase1Items = new List<SubscriptionSchedulePhaseItem>
        {
            new() { PriceId = "old-seat-price", Quantity = 10 }
        };
        var phase1Discounts = new List<SubscriptionSchedulePhaseDiscount>
        {
            new() { CouponId = "proactive-coupon" }
        };
        var phase1Metadata = new Dictionary<string, string> { ["migration_cohort_id"] = "cohort-A" };

        var schedule = new SubscriptionSchedule
        {
            Id = "sub_sched_123",
            SubscriptionId = subscription.Id,
            Status = SubscriptionScheduleStatus.Active,
            Phases =
            [
                new SubscriptionSchedulePhase
                {
                    StartDate = phase1Start,
                    EndDate = phase1End,
                    Items = phase1Items,
                    Discounts = phase1Discounts,
                    Metadata = phase1Metadata,
                    ProrationBehavior = ProrationBehavior.None
                },
                new SubscriptionSchedulePhase
                {
                    StartDate = phase1End,
                    EndDate = phase1End.AddYears(1),
                    Items = [new SubscriptionSchedulePhaseItem { PriceId = "new-seat-price", Quantity = 10 }],
                    Discounts = [],
                    ProrationBehavior = ProrationBehavior.None
                }
            ]
        };
        _stripeAdapter.ListSubscriptionSchedulesAsync(Arg.Any<SubscriptionScheduleListOptions>())
            .Returns(new StripeList<SubscriptionSchedule> { Data = [schedule] });

        await _command.Run(organization);

        await _stripeAdapter.Received(1).UpdateSubscriptionScheduleAsync(
            "sub_sched_123",
            Arg.Is<SubscriptionScheduleUpdateOptions>(opts =>
                opts.Phases[0].StartDate == phase1Start &&
                opts.Phases[0].EndDate == phase1End &&
                opts.Phases[0].ProrationBehavior == ProrationBehavior.None &&
                opts.Phases[0].Items.Count == 1 &&
                opts.Phases[0].Items[0].Price == "old-seat-price" &&
                opts.Phases[0].Items[0].Quantity == 10 &&
                opts.Phases[0].Discounts != null &&
                opts.Phases[0].Discounts.Count == 1 &&
                opts.Phases[0].Discounts[0].Discount == "di_proactive" &&
                opts.Phases[0].Discounts[0].Coupon == null &&
                opts.Phases[0].Discounts.All(d => d.Coupon != "customer-level-coupon") &&
                opts.Phases[0].Metadata == phase1Metadata));
    }

    [Fact]
    public async Task Run_MigrationCohort_TrialingPhase1_CarriesTrialEndOnlyOnPhase1()
    {
        var organization = CreateOrganization();
        SetupOfferEligible();
        SetupMigrationCohortAssignment(organization);

        var subscription = CreateSubscription();
        SetupGetSubscription(organization, subscription);
        var schedule = SetupActiveScheduleWithTwoPhases(subscription);
        var trialEnd = schedule.Phases[0].EndDate;
        schedule.Phases[0].TrialEnd = trialEnd;

        await _command.Run(organization);

        await _stripeAdapter.Received(1).UpdateSubscriptionScheduleAsync(
            "sub_sched_123",
            Arg.Is<SubscriptionScheduleUpdateOptions>(opts =>
                (DateTime?)opts.Phases[0].TrialEnd == trialEnd &&
                opts.Phases[1].TrialEnd == null));
    }

    [Fact]
    public async Task Run_MigrationCohort_NoTrial_LeavesPhase1TrialEndNull()
    {
        var organization = CreateOrganization();
        SetupOfferEligible();
        SetupMigrationCohortAssignment(organization);

        var subscription = CreateSubscription();
        SetupGetSubscription(organization, subscription);
        SetupActiveScheduleWithTwoPhases(subscription);

        await _command.Run(organization);

        await _stripeAdapter.Received(1).UpdateSubscriptionScheduleAsync(
            "sub_sched_123",
            Arg.Is<SubscriptionScheduleUpdateOptions>(opts => opts.Phases[0].TrialEnd == null));
    }

    [Fact]
    public async Task Run_MigrationCohort_Phase1CouponConsumed_NotReMintedOntoPhase1()
    {
        var organization = CreateOrganization();
        SetupOfferEligible();
        SetupMigrationCohortAssignment(organization);

        // A `once`-duration coupon recorded on Phase 1 that has already been consumed on the current
        // invoice: still on the phase's Discounts, but gone from subscription.Discounts. Re-emitting
        // it by coupon id would re-mint the live discount, so Phase 1 must carry nothing.
        var subscription = CreateSubscription();
        subscription.Discounts = [];
        SetupGetSubscription(organization, subscription);

        var phase1End = DateTime.UtcNow.AddDays(180);
        var schedule = new SubscriptionSchedule
        {
            Id = "sub_sched_123",
            SubscriptionId = subscription.Id,
            Status = SubscriptionScheduleStatus.Active,
            Phases =
            [
                new SubscriptionSchedulePhase
                {
                    StartDate = DateTime.UtcNow.AddDays(-90), EndDate = phase1End,
                    Items = [],
                    Discounts = [new SubscriptionSchedulePhaseDiscount { CouponId = "consumed-once-coupon" }],
                    ProrationBehavior = ProrationBehavior.None
                },
                new SubscriptionSchedulePhase
                {
                    StartDate = phase1End, EndDate = phase1End.AddYears(1),
                    Items = [], Discounts = [], ProrationBehavior = ProrationBehavior.None
                }
            ]
        };
        _stripeAdapter.ListSubscriptionSchedulesAsync(Arg.Any<SubscriptionScheduleListOptions>())
            .Returns(new StripeList<SubscriptionSchedule> { Data = [schedule] });

        await _command.Run(organization);

        await _stripeAdapter.Received(1).UpdateSubscriptionScheduleAsync(
            "sub_sched_123",
            Arg.Is<SubscriptionScheduleUpdateOptions>(opts =>
                opts.Phases[0].Discounts == null));
    }

    [Fact]
    public async Task Run_MigrationCohort_StacksOnExistingProactiveCouponOnPhase2_BothCouponsPresentInUpdate()
    {
        var organization = CreateOrganization();
        SetupOfferEligible();
        SetupMigrationCohortAssignment(organization);

        var subscription = CreateSubscription();
        SetupGetSubscription(organization, subscription);

        var phase1End = DateTime.UtcNow.AddDays(180);
        var schedule = new SubscriptionSchedule
        {
            Id = "sub_sched_123",
            SubscriptionId = subscription.Id,
            Status = SubscriptionScheduleStatus.Active,
            Phases =
            [
                new SubscriptionSchedulePhase
                {
                    StartDate = DateTime.UtcNow.AddDays(-90),
                    EndDate = phase1End,
                    Items = [],
                    ProrationBehavior = ProrationBehavior.None
                },
                new SubscriptionSchedulePhase
                {
                    StartDate = phase1End,
                    EndDate = phase1End.AddYears(1),
                    Items = [],
                    Discounts = [new SubscriptionSchedulePhaseDiscount { CouponId = "proactive-phase2-coupon" }],
                    ProrationBehavior = ProrationBehavior.None
                }
            ]
        };
        _stripeAdapter.ListSubscriptionSchedulesAsync(Arg.Any<SubscriptionScheduleListOptions>())
            .Returns(new StripeList<SubscriptionSchedule> { Data = [schedule] });

        await _command.Run(organization);

        await _stripeAdapter.Received(1).UpdateSubscriptionScheduleAsync(
            "sub_sched_123",
            Arg.Is<SubscriptionScheduleUpdateOptions>(opts =>
                opts.Phases[1].Discounts != null &&
                opts.Phases[1].Discounts.Count == 2 &&
                opts.Phases[1].Discounts.Any(d => d.Coupon == "proactive-phase2-coupon") &&
                opts.Phases[1].Discounts.Any(d => d.Coupon == ChurnCouponCode)));
    }

    [Fact]
    public async Task Run_MigrationCohort_Phase2ItemDiscount_PreservedOnRebuild()
    {
        var organization = CreateOrganization();
        SetupOfferEligible();
        SetupMigrationCohortAssignment(organization);

        var subscription = CreateSubscription();
        SetupGetSubscription(organization, subscription);

        var phase1End = DateTime.UtcNow.AddDays(180);
        var schedule = new SubscriptionSchedule
        {
            Id = "sub_sched_123",
            SubscriptionId = subscription.Id,
            Status = SubscriptionScheduleStatus.Active,
            Phases =
            [
                new SubscriptionSchedulePhase
                {
                    StartDate = DateTime.UtcNow.AddDays(-90), EndDate = phase1End,
                    Items = [], ProrationBehavior = ProrationBehavior.None
                },
                new SubscriptionSchedulePhase
                {
                    StartDate = phase1End,
                    EndDate = phase1End.AddYears(1),
                    Items =
                    [
                        new SubscriptionSchedulePhaseItem
                        {
                            PriceId = "new-seat-price",
                            Quantity = 10,
                            Discounts = [new SubscriptionSchedulePhaseItemDiscount { CouponId = "item-coupon" }]
                        }
                    ],
                    ProrationBehavior = ProrationBehavior.None
                }
            ]
        };
        _stripeAdapter.ListSubscriptionSchedulesAsync(Arg.Any<SubscriptionScheduleListOptions>())
            .Returns(new StripeList<SubscriptionSchedule> { Data = [schedule] });

        await _command.Run(organization);

        await _stripeAdapter.Received(1).UpdateSubscriptionScheduleAsync(
            "sub_sched_123",
            Arg.Is<SubscriptionScheduleUpdateOptions>(opts =>
                opts.Phases[1].Items[0].Discounts != null &&
                opts.Phases[1].Items[0].Discounts.Any(d => d.Coupon == "item-coupon")));
    }

    [Fact]
    public async Task Run_MigrationCohort_Phase1ItemDiscount_PreservedByMirror()
    {
        var organization = CreateOrganization();
        SetupOfferEligible();
        SetupMigrationCohortAssignment(organization);

        var subscription = CreateSubscription();
        SetupGetSubscription(organization, subscription);

        var phase1End = DateTime.UtcNow.AddDays(180);
        var schedule = new SubscriptionSchedule
        {
            Id = "sub_sched_123",
            SubscriptionId = subscription.Id,
            Status = SubscriptionScheduleStatus.Active,
            Phases =
            [
                new SubscriptionSchedulePhase
                {
                    StartDate = DateTime.UtcNow.AddDays(-90),
                    EndDate = phase1End,
                    Items =
                    [
                        new SubscriptionSchedulePhaseItem
                        {
                            PriceId = "old-seat-price",
                            Quantity = 10,
                            Discounts = [new SubscriptionSchedulePhaseItemDiscount { CouponId = "phase1-item-coupon" }]
                        }
                    ],
                    ProrationBehavior = ProrationBehavior.None
                },
                new SubscriptionSchedulePhase
                {
                    StartDate = phase1End, EndDate = phase1End.AddYears(1),
                    Items = [], Discounts = [], ProrationBehavior = ProrationBehavior.None
                }
            ]
        };
        _stripeAdapter.ListSubscriptionSchedulesAsync(Arg.Any<SubscriptionScheduleListOptions>())
            .Returns(new StripeList<SubscriptionSchedule> { Data = [schedule] });

        await _command.Run(organization);

        await _stripeAdapter.Received(1).UpdateSubscriptionScheduleAsync(
            "sub_sched_123",
            Arg.Is<SubscriptionScheduleUpdateOptions>(opts =>
                opts.Phases[0].Items[0].Discounts != null &&
                opts.Phases[0].Items[0].Discounts.Any(d => d.Coupon == "phase1-item-coupon")));
    }

    [Fact]
    public async Task Run_MigrationCohort_LiveSubscriptionDiscount_CarriedOntoPhase2ByDiscountId()
    {
        // A discount that's currently live on the subscription (e.g. a "forever" discount from
        // Phase 1) must be carried onto Phase 2 too, referenced by its discount id -- not
        // re-granted as a new coupon, which would re-mint a `once`-duration coupon.
        var organization = CreateOrganization();
        SetupOfferEligible();
        SetupMigrationCohortAssignment(organization);

        var subscription = CreateSubscription();
        subscription.Discounts = [new Discount { Id = "di_live", Source = new DiscountSource { Coupon = new Coupon { Id = "live-coupon" } } }];
        SetupGetSubscription(organization, subscription);
        SetupActiveScheduleWithTwoPhases(subscription);

        await _command.Run(organization);

        await _stripeAdapter.Received(1).UpdateSubscriptionScheduleAsync(
            "sub_sched_123",
            Arg.Is<SubscriptionScheduleUpdateOptions>(opts =>
                opts.Phases[1].Discounts != null &&
                opts.Phases[1].Discounts.Any(d => d.Discount == "di_live") &&
                opts.Phases[1].Discounts.Any(d => d.Coupon == ChurnCouponCode)));
    }

    [Fact]
    public async Task Run_MigrationCohort_Phase2AlreadyHasChurnAndLiveDiscountCoupon_NoStripeCall()
    {
        // The footprint no-op check must resolve the live subscription discount (carried by
        // discount id) back to its coupon id so it compares like-for-like against what Phase 2
        // already shows (by coupon id, since Phase 2 is unactivated) -- otherwise the skip would
        // never fire once a live discount is part of the rebuild.
        var organization = CreateOrganization();
        SetupOfferEligible();
        SetupMigrationCohortAssignment(organization);

        var subscription = CreateSubscription();
        subscription.Discounts = [new Discount { Id = "di_live", Source = new DiscountSource { Coupon = new Coupon { Id = "live-coupon" } } }];
        SetupGetSubscription(organization, subscription);

        var phase1End = DateTime.UtcNow.AddDays(180);
        var schedule = new SubscriptionSchedule
        {
            Id = "sub_sched_123",
            SubscriptionId = subscription.Id,
            Status = SubscriptionScheduleStatus.Active,
            Phases =
            [
                new SubscriptionSchedulePhase
                {
                    StartDate = DateTime.UtcNow.AddDays(-90), EndDate = phase1End,
                    Items = [], ProrationBehavior = ProrationBehavior.None
                },
                new SubscriptionSchedulePhase
                {
                    StartDate = phase1End,
                    EndDate = phase1End.AddYears(1),
                    Items = [],
                    Discounts =
                    [
                        new SubscriptionSchedulePhaseDiscount { CouponId = "live-coupon" },
                        new SubscriptionSchedulePhaseDiscount { CouponId = ChurnCouponCode }
                    ],
                    ProrationBehavior = ProrationBehavior.None
                }
            ]
        };
        _stripeAdapter.ListSubscriptionSchedulesAsync(Arg.Any<SubscriptionScheduleListOptions>())
            .Returns(new StripeList<SubscriptionSchedule> { Data = [schedule] });

        var result = await _command.Run(organization);

        Assert.True(result.Success);
        await _stripeAdapter.DidNotReceive().UpdateSubscriptionScheduleAsync(
            Arg.Any<string>(), Arg.Any<SubscriptionScheduleUpdateOptions>());
    }

    [Fact]
    public async Task Run_MigrationCohort_CustomerLevelDiscount_IsMirroredIntoPhase2Discounts_StacksWithChurnCoupon()
    {
        var organization = CreateOrganization();
        SetupOfferEligible();
        SetupMigrationCohortAssignment(organization);

        var subscription = CreateSubscription(customerDiscount: new Discount
        {
            Source = new DiscountSource { Coupon = new Coupon { Id = "customer-level-coupon" } }
        });
        SetupGetSubscription(organization, subscription);
        SetupActiveScheduleWithTwoPhases(subscription);

        await _command.Run(organization);

        await _stripeAdapter.Received(1).UpdateSubscriptionScheduleAsync(
            "sub_sched_123",
            Arg.Is<SubscriptionScheduleUpdateOptions>(opts =>
                opts.Phases[1].Discounts != null &&
                opts.Phases[1].Discounts.Any(d => d.Coupon == "customer-level-coupon") &&
                opts.Phases[1].Discounts.Any(d => d.Coupon == ChurnCouponCode)));
    }

    [Fact]
    public async Task Run_MigrationCohort_CustomerDiscount_NotAddedToPhase1()
    {
        var organization = CreateOrganization();
        SetupOfferEligible();
        SetupMigrationCohortAssignment(organization);

        var subscription = CreateSubscription(customerDiscount: new Discount
        {
            Source = new DiscountSource { Coupon = new Coupon { Id = "customer-level-coupon" } }
        });
        SetupGetSubscription(organization, subscription);
        SetupActiveScheduleWithTwoPhases(subscription);

        await _command.Run(organization);

        // Phase 1 is the active phase; the customer coupon must NOT be injected there (it would
        // re-stack on the already-billed period). It only reaches the future Phase 2.
        await _stripeAdapter.Received(1).UpdateSubscriptionScheduleAsync(
            "sub_sched_123",
            Arg.Is<SubscriptionScheduleUpdateOptions>(opts =>
                opts.Phases[0].Discounts == null ||
                opts.Phases[0].Discounts.All(d => d.Coupon != "customer-level-coupon")));
    }

    [Fact]
    public async Task Run_MigrationCohort_InvokedTwice_AppliesCouponOnce_AppliedDateNotOverwritten()
    {
        var organization = CreateOrganization();
        SetupOfferEligible();
        var assignment = SetupMigrationCohortAssignment(organization);

        var subscription = CreateSubscription();
        SetupGetSubscription(organization, subscription);

        var phase1End = DateTime.UtcNow.AddDays(180);
        var firstCallSchedule = new SubscriptionSchedule
        {
            Id = "sub_sched_123",
            SubscriptionId = subscription.Id,
            Status = SubscriptionScheduleStatus.Active,
            Phases =
            [
                new SubscriptionSchedulePhase
                {
                    StartDate = DateTime.UtcNow.AddDays(-90), EndDate = phase1End,
                    Items = [], ProrationBehavior = ProrationBehavior.None
                },
                new SubscriptionSchedulePhase
                {
                    StartDate = phase1End, EndDate = phase1End.AddYears(1),
                    Items = [], Discounts = [], ProrationBehavior = ProrationBehavior.None
                }
            ]
        };
        // Second call: coupon is already on Phase 2 (idempotency from a prior redeem).
        var secondCallSchedule = new SubscriptionSchedule
        {
            Id = "sub_sched_123",
            SubscriptionId = subscription.Id,
            Status = SubscriptionScheduleStatus.Active,
            Phases =
            [
                new SubscriptionSchedulePhase
                {
                    StartDate = DateTime.UtcNow.AddDays(-90), EndDate = phase1End,
                    Items = [], ProrationBehavior = ProrationBehavior.None
                },
                new SubscriptionSchedulePhase
                {
                    StartDate = phase1End, EndDate = phase1End.AddYears(1),
                    Items = [],
                    Discounts = [new SubscriptionSchedulePhaseDiscount { CouponId = ChurnCouponCode }],
                    ProrationBehavior = ProrationBehavior.None
                }
            ]
        };
        _stripeAdapter.ListSubscriptionSchedulesAsync(Arg.Any<SubscriptionScheduleListOptions>())
            .Returns(
                new StripeList<SubscriptionSchedule> { Data = [firstCallSchedule] },
                new StripeList<SubscriptionSchedule> { Data = [secondCallSchedule] });

        await _command.Run(organization);
        var firstAppliedDate = assignment.ChurnDiscountAppliedDate;

        // Simulate the second call's revalidation: ChurnDiscountAppliedDate carries forward.
        _assignmentRepository.GetByOrganizationIdAsync(organization.Id).Returns(assignment);

        await _command.Run(organization);

        // Only one Stripe update; second call is a no-op at the Stripe layer.
        await _stripeAdapter.Received(1).UpdateSubscriptionScheduleAsync(
            Arg.Any<string>(), Arg.Any<SubscriptionScheduleUpdateOptions>());
        Assert.Equal(firstAppliedDate, assignment.ChurnDiscountAppliedDate);
    }

    [Fact]
    public async Task Run_ChurnOnlyCohort_AppliesCoupon_WritesAppliedDate_WithinTolerance()
    {
        var organization = CreateOrganization();
        SetupOfferEligible();
        SetupChurnOnlyCohortAssignment(organization);

        var subscription = CreateSubscription();
        SetupGetSubscription(organization, subscription);

        var before = DateTime.UtcNow;

        var result = await _command.Run(organization);

        Assert.True(result.Success);

        await _stripeAdapter.Received(1).UpdateSubscriptionAsync(
            subscription.Id,
            Arg.Is<SubscriptionUpdateOptions>(opts =>
                opts.Discounts.Any(d => d.Coupon == ChurnCouponCode)));

        await _assignmentRepository.Received(1).ReplaceAsync(
            Arg.Is<OrganizationPlanMigrationCohortAssignment>(a =>
                a.ChurnDiscountAppliedDate != null
                && a.ChurnDiscountAppliedDate >= before
                && a.ChurnDiscountAppliedDate <= DateTime.UtcNow.AddSeconds(1)));
    }

    [Fact]
    public async Task Run_ChurnOnlyCohort_CustomerLevelDiscount_IsMirroredIntoSubscriptionDiscounts_StacksWithChurnCoupon()
    {
        var organization = CreateOrganization();
        SetupOfferEligible();
        SetupChurnOnlyCohortAssignment(organization);

        var subscription = CreateSubscription(customerDiscount: new Discount
        {
            Source = new DiscountSource { Coupon = new Coupon { Id = "customer-level-coupon" } }
        });
        SetupGetSubscription(organization, subscription);

        await _command.Run(organization);

        await _stripeAdapter.Received(1).UpdateSubscriptionAsync(
            subscription.Id,
            Arg.Is<SubscriptionUpdateOptions>(opts =>
                opts.Discounts.Any(d => d.Coupon == "customer-level-coupon") &&
                opts.Discounts.Any(d => d.Coupon == ChurnCouponCode)));
    }

    [Fact]
    public async Task Run_ChurnOnlyCohort_CustomerDiscountAlsoOnSubscription_NotDoubleAdded()
    {
        var organization = CreateOrganization();
        SetupOfferEligible();
        SetupChurnOnlyCohortAssignment(organization);

        var subscription = CreateSubscription(customerDiscount: new Discount
        {
            Source = new DiscountSource { Coupon = new Coupon { Id = "shared-coupon" } }
        });
        // The same coupon id is already present on the subscription's discounts.
        subscription.Discounts = [new Discount { Source = new DiscountSource { Coupon = new Coupon { Id = "shared-coupon" } } }];
        SetupGetSubscription(organization, subscription);

        await _command.Run(organization);

        await _stripeAdapter.Received(1).UpdateSubscriptionAsync(
            subscription.Id,
            Arg.Is<SubscriptionUpdateOptions>(opts =>
                opts.Discounts.Count(d => d.Coupon == "shared-coupon") == 1 &&
                opts.Discounts.Any(d => d.Coupon == ChurnCouponCode)));
    }

    [Fact]
    public async Task Run_ChurnOnlyCohort_25PercentForeverCustomer_Plus15PercentOnceChurn_BothStacked()
    {
        // PM-38422 repro at the command layer: the 25%-off-forever customer discount must stack with
        // the 15%-off-once churn coupon, customer coupon first. (Dollar math validated via §6 test clocks.)
        var organization = CreateOrganization();
        SetupOfferEligible();
        SetupChurnOnlyCohortAssignment(organization);

        var subscription = CreateSubscription(customerDiscount: new Discount
        {
            Source = new DiscountSource { Coupon = new Coupon { Id = "forever-25" } }
        });
        subscription.Discounts = [];
        SetupGetSubscription(organization, subscription);

        await _command.Run(organization);

        await _stripeAdapter.Received(1).UpdateSubscriptionAsync(
            subscription.Id,
            Arg.Is<SubscriptionUpdateOptions>(opts =>
                opts.Discounts.Count == 2 &&
                opts.Discounts[0].Coupon == "forever-25" &&
                opts.Discounts[1].Coupon == ChurnCouponCode));
    }

    [Fact]
    public async Task Run_ChurnOnlyCohort_AlreadyRedeemed_CustomerDiscountStillShadowed_HealsOnRetry()
    {
        // H1 self-heal: churn coupon already applied (prior redeem) but the customer coupon still
        // shadowed — the merged-set guard must NOT short-circuit; the update runs and adds it.
        var organization = CreateOrganization();
        SetupOfferEligible();
        SetupChurnOnlyCohortAssignment(organization);

        var subscription = CreateSubscription(customerDiscount: new Discount
        {
            Source = new DiscountSource { Coupon = new Coupon { Id = "customer-level-coupon" } }
        });
        // The churn coupon is already a live discount on the subscription -- carried forward by
        // discount id (not re-granted by coupon id) so a `once`-duration coupon isn't re-minted.
        subscription.Discounts = [new Discount { Id = "di_churn_existing", Source = new DiscountSource { Coupon = new Coupon { Id = ChurnCouponCode } } }];
        SetupGetSubscription(organization, subscription);

        await _command.Run(organization);

        await _stripeAdapter.Received(1).UpdateSubscriptionAsync(
            subscription.Id,
            Arg.Is<SubscriptionUpdateOptions>(opts =>
                opts.Discounts.Any(d => d.Coupon == "customer-level-coupon") &&
                opts.Discounts.Any(d => d.Discount == "di_churn_existing")));
    }

    [Fact]
    public async Task Run_ChurnOnlyCohort_MergedSetEqualsCurrent_NoStripeCall_PreservesAppliedDate()
    {
        // A true no-op (merged == current): churn coupon AND customer coupon already both present
        // on the subscription. The Stripe call is skipped and ChurnDiscountAppliedDate is preserved.
        var organization = CreateOrganization();
        SetupOfferEligible();
        var assignment = SetupChurnOnlyCohortAssignment(organization);
        var originalAppliedDate = DateTime.UtcNow.AddDays(-3);
        assignment.ChurnDiscountAppliedDate = originalAppliedDate;

        var subscription = CreateSubscription(customerDiscount: new Discount
        {
            Source = new DiscountSource { Coupon = new Coupon { Id = "customer-level-coupon" } }
        });
        subscription.Discounts =
        [
            new Discount { Source = new DiscountSource { Coupon = new Coupon { Id = "customer-level-coupon" } } },
            new Discount { Source = new DiscountSource { Coupon = new Coupon { Id = ChurnCouponCode } } }
        ];
        SetupGetSubscription(organization, subscription);

        var result = await _command.Run(organization);

        Assert.True(result.Success);
        await _stripeAdapter.DidNotReceive().UpdateSubscriptionAsync(
            Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>());
        await _assignmentRepository.DidNotReceive().ReplaceAsync(
            Arg.Any<OrganizationPlanMigrationCohortAssignment>());
        Assert.Equal(originalAppliedDate, assignment.ChurnDiscountAppliedDate);
    }

    [Fact]
    public async Task Run_MigrationCohort_StripeUpdateScheduleThrows_AppliedDateNotWritten_ExceptionBubbles()
    {
        var organization = CreateOrganization();
        SetupOfferEligible();
        SetupMigrationCohortAssignment(organization);

        var subscription = CreateSubscription();
        SetupGetSubscription(organization, subscription);
        SetupActiveScheduleWithTwoPhases(subscription);

        _stripeAdapter.UpdateSubscriptionScheduleAsync(Arg.Any<string>(), Arg.Any<SubscriptionScheduleUpdateOptions>())
            .Returns<SubscriptionSchedule>(_ => throw new StripeException
            {
                StripeError = new StripeError { Code = "api_error", Message = "internal" }
            });

        var result = await _command.Run(organization);

        // Bubbles to BaseBillingCommand -> Unhandled.
        Assert.True(result.IsT3);
        await _assignmentRepository.DidNotReceive().ReplaceAsync(
            Arg.Any<OrganizationPlanMigrationCohortAssignment>());
    }

    [Fact]
    public async Task RedeemForChurnOnlyCohort_StripeUpdateThrows_RollsBackAppliedDate_OriginalExceptionBubbles()
    {
        var organization = CreateOrganization();
        SetupOfferEligible();
        SetupChurnOnlyCohortAssignment(organization);

        var subscription = CreateSubscription();
        SetupGetSubscription(organization, subscription);

        _stripeAdapter.UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>())
            .Returns<Subscription>(_ => throw new StripeException
            {
                StripeError = new StripeError { Code = "api_error", Message = "internal" }
            });

        // Snapshot ChurnDiscountAppliedDate at each ReplaceAsync call. The command mutates the
        // same assignment instance for both the stamp and the rollback, so we can't compare
        // against the final state post-await -- capture at call time.
        var appliedDatesAtCallTime = new List<DateTime?>();
        _ = _assignmentRepository.ReplaceAsync(Arg.Do<OrganizationPlanMigrationCohortAssignment>(a =>
            appliedDatesAtCallTime.Add(a.ChurnDiscountAppliedDate)));

        var result = await _command.Run(organization);

        Assert.True(result.IsT3);

        // First call: stamp written (non-null). Second call: rollback (null).
        Assert.Equal(2, appliedDatesAtCallTime.Count);
        Assert.NotNull(appliedDatesAtCallTime[0]);
        Assert.Null(appliedDatesAtCallTime[1]);
    }

    [Fact]
    public async Task RedeemForChurnOnlyCohort_StripeFailsAndRollbackAlsoFails_FieldStaysSet_OriginalExceptionBubbles_RollbackErrorLogged()
    {
        var logger = Substitute.For<ILogger<RedeemChurnMitigationOfferCommand>>();
        var command = new RedeemChurnMitigationOfferCommand(
            logger, _getOfferQuery, _assignmentRepository, _cohortRepository, _stripeAdapter);

        var organization = CreateOrganization();
        SetupOfferEligible();
        var assignment = SetupChurnOnlyCohortAssignment(organization);

        var subscription = CreateSubscription();
        SetupGetSubscription(organization, subscription);

        var stripeException = new StripeException
        {
            StripeError = new StripeError { Code = "api_error", Message = "internal" }
        };
        _stripeAdapter.UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>())
            .Returns<Subscription>(_ => throw stripeException);

        // First ReplaceAsync (the stamp) succeeds; second ReplaceAsync (the rollback) throws.
        // Snapshot ChurnDiscountAppliedDate at call time -- the command mutates the same
        // assignment instance, so a post-await field check can't distinguish the two calls.
        var appliedDatesAtCallTime = new List<DateTime?>();
        var callCount = 0;
        var rollbackException = new InvalidOperationException("db down");
        _ = _assignmentRepository.ReplaceAsync(Arg.Do<OrganizationPlanMigrationCohortAssignment>(a =>
            {
                appliedDatesAtCallTime.Add(a.ChurnDiscountAppliedDate);
                callCount++;
                if (callCount == 2)
                {
                    throw rollbackException;
                }
            }));

        var result = await command.Run(organization);

        // BaseBillingCommand catches the original Stripe exception (not the rollback exception)
        // and converts it to Unhandled (IsT3).
        Assert.True(result.IsT3);

        // First call: stamp written (non-null). Second call: rollback attempt (null) -- but that
        // call threw, so the persisted ChurnDiscountAppliedDate remains the non-null stamp value
        // and ops must clear it manually.
        Assert.Equal(2, appliedDatesAtCallTime.Count);
        Assert.NotNull(appliedDatesAtCallTime[0]);
        Assert.Null(appliedDatesAtCallTime[1]);

        // Two Error calls are expected here: BaseBillingCommand's generic StripeException handler
        // logs the original Stripe failure, then the rollback's own catch logs its failure too.
        logger.Received().Log(
            LogLevel.Error,
            Arg.Any<EventId>(),
            Arg.Any<object>(),
            Arg.Any<Exception>(),
            Arg.Any<Func<object, Exception?, string>>());
    }

    [Fact]
    public async Task Run_MigrationCohort_ScheduleHasOnlyOnePhaseAfterFilter_ReturnsFailure()
    {
        var organization = CreateOrganization();
        SetupOfferEligible();
        SetupMigrationCohortAssignment(organization);

        var subscription = CreateSubscription();
        SetupGetSubscription(organization, subscription);

        var phase1End = DateTime.UtcNow.AddDays(180);
        var schedule = new SubscriptionSchedule
        {
            Id = "sub_sched_123",
            SubscriptionId = subscription.Id,
            Status = SubscriptionScheduleStatus.Active,
            Phases =
            [
                // Phase 1 still active
                new SubscriptionSchedulePhase
                {
                    StartDate = DateTime.UtcNow.AddDays(-90), EndDate = phase1End,
                    Items = [], ProrationBehavior = ProrationBehavior.None
                },
                // Phase 2 already ended in the past -- gets filtered out by EndDate > now.
                new SubscriptionSchedulePhase
                {
                    StartDate = DateTime.UtcNow.AddYears(-2),
                    EndDate = DateTime.UtcNow.AddDays(-1),
                    Items = [], ProrationBehavior = ProrationBehavior.None
                }
            ]
        };
        _stripeAdapter.ListSubscriptionSchedulesAsync(Arg.Any<SubscriptionScheduleListOptions>())
            .Returns(new StripeList<SubscriptionSchedule> { Data = [schedule] });

        var result = await _command.Run(organization);

        Assert.True(result.IsT2);
        await _stripeAdapter.DidNotReceive().UpdateSubscriptionScheduleAsync(
            Arg.Any<string>(), Arg.Any<SubscriptionScheduleUpdateOptions>());
    }

    [Fact]
    public async Task Run_MigrationCohort_ScheduleHasThreeUnexpiredPhases_LogsWarning_ReturnsFailure()
    {
        var logger = Substitute.For<ILogger<RedeemChurnMitigationOfferCommand>>();
        var command = new RedeemChurnMitigationOfferCommand(
            logger, _getOfferQuery, _assignmentRepository, _cohortRepository, _stripeAdapter);

        var organization = CreateOrganization();
        SetupOfferEligible();
        SetupMigrationCohortAssignment(organization);

        var subscription = CreateSubscription();
        SetupGetSubscription(organization, subscription);

        var phase1End = DateTime.UtcNow.AddDays(180);
        var phase2End = phase1End.AddYears(1);
        var schedule = new SubscriptionSchedule
        {
            Id = "sub_sched_123",
            SubscriptionId = subscription.Id,
            Status = SubscriptionScheduleStatus.Active,
            Phases =
            [
                new SubscriptionSchedulePhase
                {
                    StartDate = DateTime.UtcNow.AddDays(-90), EndDate = phase1End,
                    Items = [], ProrationBehavior = ProrationBehavior.None
                },
                new SubscriptionSchedulePhase
                {
                    StartDate = phase1End, EndDate = phase2End,
                    Items = [], ProrationBehavior = ProrationBehavior.None
                },
                new SubscriptionSchedulePhase
                {
                    StartDate = phase2End, EndDate = phase2End.AddYears(1),
                    Items = [], ProrationBehavior = ProrationBehavior.None
                }
            ]
        };
        _stripeAdapter.ListSubscriptionSchedulesAsync(Arg.Any<SubscriptionScheduleListOptions>())
            .Returns(new StripeList<SubscriptionSchedule> { Data = [schedule] });

        var result = await command.Run(organization);

        Assert.True(result.IsT2);
        await _stripeAdapter.DidNotReceive().UpdateSubscriptionScheduleAsync(
            Arg.Any<string>(), Arg.Any<SubscriptionScheduleUpdateOptions>());
        logger.Received(1).Log(
            LogLevel.Warning,
            Arg.Any<EventId>(),
            Arg.Any<object>(),
            Arg.Any<Exception>(),
            Arg.Any<Func<object, Exception?, string>>());
    }

    // ---- helpers ----

    private static Organization CreateOrganization() => new()
    {
        Id = Guid.NewGuid(),
        GatewaySubscriptionId = "sub_123"
    };

    private static Subscription CreateSubscription(Discount? customerDiscount = null) =>
        new()
        {
            Id = "sub_123",
            CustomerId = "cus_123",
            Customer = new Customer { Id = "cus_123", Discount = customerDiscount },
            Items = new StripeList<SubscriptionItem> { Data = [] }
        };

    private void SetupGetSubscription(Organization organization, Subscription subscription)
    {
        _stripeAdapter
            .GetSubscriptionAsync(organization.GatewaySubscriptionId, Arg.Any<SubscriptionGetOptions>())
            .Returns(subscription);
    }

    private void SetupOfferEligible() =>
        _getOfferQuery.Run(Arg.Any<Organization>()).Returns(new ChurnMitigationOfferResult(
            CouponId: ChurnCouponCode,
            PercentOff: 15m,
            AmountOff: null,
            Duration: "once",
            DurationInMonths: null,
            Name: "Churn 15% off"));

    private OrganizationPlanMigrationCohortAssignment SetupMigrationCohortAssignment(Organization organization)
    {
        var cohortId = Guid.NewGuid();
        var assignment = new OrganizationPlanMigrationCohortAssignment
        {
            Id = Guid.NewGuid(),
            OrganizationId = organization.Id,
            CohortId = cohortId
        };
        _assignmentRepository.GetByOrganizationIdAsync(organization.Id).Returns(assignment);
        _cohortRepository.GetByIdAsync(cohortId).Returns(new OrganizationPlanMigrationCohort
        {
            Id = cohortId,
            Name = "migration-cohort",
            MigrationPathId = MigrationPathId.Enterprise2020AnnualToCurrent,
            ChurnDiscountCouponCode = ChurnCouponCode,
            IsActive = true
        });
        return assignment;
    }

    private OrganizationPlanMigrationCohortAssignment SetupChurnOnlyCohortAssignment(Organization organization)
    {
        var cohortId = Guid.NewGuid();
        var assignment = new OrganizationPlanMigrationCohortAssignment
        {
            Id = Guid.NewGuid(),
            OrganizationId = organization.Id,
            CohortId = cohortId
        };
        _assignmentRepository.GetByOrganizationIdAsync(organization.Id).Returns(assignment);
        _cohortRepository.GetByIdAsync(cohortId).Returns(new OrganizationPlanMigrationCohort
        {
            Id = cohortId,
            Name = "churn-only-cohort",
            MigrationPathId = null,
            ChurnDiscountCouponCode = ChurnCouponCode,
            IsActive = true
        });
        return assignment;
    }

    private SubscriptionSchedule SetupActiveScheduleWithTwoPhases(Subscription subscription)
    {
        var phase1End = DateTime.UtcNow.AddDays(180);
        var schedule = new SubscriptionSchedule
        {
            Id = "sub_sched_123",
            SubscriptionId = subscription.Id,
            Status = SubscriptionScheduleStatus.Active,
            Phases =
            [
                new SubscriptionSchedulePhase
                {
                    StartDate = DateTime.UtcNow.AddDays(-90), EndDate = phase1End,
                    Items = [], ProrationBehavior = ProrationBehavior.None
                },
                new SubscriptionSchedulePhase
                {
                    StartDate = phase1End, EndDate = phase1End.AddYears(1),
                    Items = [], Discounts = [], ProrationBehavior = ProrationBehavior.None
                }
            ]
        };
        _stripeAdapter.ListSubscriptionSchedulesAsync(Arg.Any<SubscriptionScheduleListOptions>())
            .Returns(new StripeList<SubscriptionSchedule> { Data = [schedule] });
        return schedule;
    }
}
