using Bit.Core.AdminConsole.Entities;
using Bit.Core.Billing.Constants;
using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Organizations.Models;
using Bit.Core.Billing.Organizations.Queries;
using Bit.Core.Billing.Pricing;
using Bit.Core.Billing.Services;
using Bit.Core.Billing.Settings;
using Bit.Core.Billing.Subscriptions.Schedules;
using Bit.Core.Models.Data.Organizations.OrganizationUsers;
using Bit.Core.Repositories;
using Bit.Core.Settings;
using Bit.Core.Test.Billing.Mocks;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ReturnsExtensions;
using Stripe;
using Xunit;

namespace Bit.Core.Test.Billing.Organizations.Queries;

[SutProviderCustomize]
public class GetOrganizationMetadataQueryTests
{
    [Theory, BitAutoData]
    public async Task Run_SelfHosted_ReturnsDefault(
        Organization organization,
        SutProvider<GetOrganizationMetadataQuery> sutProvider)
    {
        sutProvider.GetDependency<IGlobalSettings>().SelfHosted.Returns(true);

        var result = await sutProvider.Sut.Run(organization);

        Assert.Equal(OrganizationMetadata.Default, result);
    }

    [Theory, BitAutoData]
    public async Task Run_NoGatewaySubscriptionId_ReturnsDefaultWithOccupiedSeats(
        Organization organization,
        SutProvider<GetOrganizationMetadataQuery> sutProvider)
    {
        organization.GatewaySubscriptionId = null;

        sutProvider.GetDependency<IGlobalSettings>().SelfHosted.Returns(false);
        sutProvider.GetDependency<IOptions<BillingCapabilitySettings>>().Value
            .Returns(new BillingCapabilitySettings());
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id)
            .Returns(new OrganizationSeatCounts { Users = 10, Sponsored = 0 });

        var result = await sutProvider.Sut.Run(organization);

        Assert.NotNull(result);
        Assert.False(result.IsOnSecretsManagerStandalone);
        Assert.Equal(10, result.OrganizationOccupiedSeats);
        Assert.False(result.SubscriptionChangesBlocked);
    }

    [Theory, BitAutoData]
    public async Task Run_NoPaymentProcessor_WithGatewaySubscriptionId_ReturnsDefaultWithOccupiedSeatsWithoutCallingStripe(
        Organization organization,
        SutProvider<GetOrganizationMetadataQuery> sutProvider)
    {
        organization.GatewaySubscriptionId = "sub_123";

        sutProvider.GetDependency<IGlobalSettings>().SelfHosted.Returns(false);
        sutProvider.GetDependency<IOptions<BillingCapabilitySettings>>().Value
            .Returns(new BillingCapabilitySettings { HasPaymentProcessor = false });
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id)
            .Returns(new OrganizationSeatCounts { Users = 7, Sponsored = 0 });

        var result = await sutProvider.Sut.Run(organization);

        Assert.Equal(OrganizationMetadata.Default with { OrganizationOccupiedSeats = 7 }, result);
        Assert.Empty(sutProvider.GetDependency<ISubscriberService>().ReceivedCalls());
    }

    [Theory, BitAutoData]
    public async Task Run_NullCustomer_ReturnsDefaultWithOccupiedSeats(
        Organization organization,
        SutProvider<GetOrganizationMetadataQuery> sutProvider)
    {
        organization.GatewaySubscriptionId = "sub_123";

        sutProvider.GetDependency<IGlobalSettings>().SelfHosted.Returns(false);
        sutProvider.GetDependency<IOptions<BillingCapabilitySettings>>().Value
            .Returns(new BillingCapabilitySettings());
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id)
            .Returns(new OrganizationSeatCounts { Users = 5, Sponsored = 0 });

        sutProvider.GetDependency<ISubscriberService>()
            .GetCustomer(organization)
            .ReturnsNull();

        var result = await sutProvider.Sut.Run(organization);

        Assert.NotNull(result);
        Assert.False(result.IsOnSecretsManagerStandalone);
        Assert.Equal(5, result.OrganizationOccupiedSeats);
        Assert.False(result.SubscriptionChangesBlocked);
    }

    [Theory, BitAutoData]
    public async Task Run_NullSubscription_ReturnsDefaultWithOccupiedSeats(
        Organization organization,
        SutProvider<GetOrganizationMetadataQuery> sutProvider)
    {
        organization.GatewaySubscriptionId = "sub_123";

        var customer = new Customer();

        sutProvider.GetDependency<IGlobalSettings>().SelfHosted.Returns(false);
        sutProvider.GetDependency<IOptions<BillingCapabilitySettings>>().Value
            .Returns(new BillingCapabilitySettings());
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id)
            .Returns(new OrganizationSeatCounts { Users = 7, Sponsored = 0 });

        sutProvider.GetDependency<ISubscriberService>()
            .GetCustomer(organization)
            .Returns(customer);

        sutProvider.GetDependency<ISubscriberService>()
            .GetSubscription(organization, Arg.Is<SubscriptionGetOptions>(options =>
                options.Expand.Contains("discounts.source.coupon.applies_to")))
            .ReturnsNull();

        var result = await sutProvider.Sut.Run(organization);

        Assert.NotNull(result);
        Assert.False(result.IsOnSecretsManagerStandalone);
        Assert.Equal(7, result.OrganizationOccupiedSeats);
        Assert.False(result.SubscriptionChangesBlocked);
    }

    [Theory, BitAutoData]
    public async Task Run_WithSecretsManagerStandaloneCoupon_ReturnsMetadataWithFlag(
        Organization organization,
        SutProvider<GetOrganizationMetadataQuery> sutProvider)
    {
        organization.GatewaySubscriptionId = "sub_123";
        organization.PlanType = PlanType.EnterpriseAnnually;

        var productId = "product_123";
        var customer = new Customer();

        var subscription = new Subscription
        {
            Discounts =
            [
                new Discount
                {
                    Source = new DiscountSource { Coupon = new Coupon
                    {
                        Id = StripeConstants.CouponIDs.SecretsManagerStandalone,
                        AppliesTo = new CouponAppliesTo
                        {
                            Products = [productId]
                        }
                    } }
                }
            ],
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem
                    {
                        Plan = new Plan
                        {
                            ProductId = productId
                        }
                    }
                ]
            }
        };

        sutProvider.GetDependency<IGlobalSettings>().SelfHosted.Returns(false);
        sutProvider.GetDependency<IOptions<BillingCapabilitySettings>>().Value
            .Returns(new BillingCapabilitySettings());
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id)
            .Returns(new OrganizationSeatCounts { Users = 15, Sponsored = 0 });

        sutProvider.GetDependency<ISubscriberService>()
            .GetCustomer(organization)
            .Returns(customer);

        sutProvider.GetDependency<ISubscriberService>()
            .GetSubscription(organization, Arg.Is<SubscriptionGetOptions>(options =>
                options.Expand.Contains("discounts.source.coupon.applies_to")))
            .Returns(subscription);

        sutProvider.GetDependency<IPricingClient>()
            .GetPlanOrThrow(organization.PlanType)
            .Returns(MockPlans.Get(organization.PlanType));

        var result = await sutProvider.Sut.Run(organization);

        Assert.NotNull(result);
        Assert.True(result.IsOnSecretsManagerStandalone);
        Assert.Equal(15, result.OrganizationOccupiedSeats);
    }

    [Theory, BitAutoData]
    public async Task Run_WithoutSecretsManagerStandaloneCoupon_ReturnsMetadataWithoutFlag(
        Organization organization,
        SutProvider<GetOrganizationMetadataQuery> sutProvider)
    {
        organization.GatewaySubscriptionId = "sub_123";
        organization.PlanType = PlanType.TeamsAnnually;

        var customer = new Customer();

        var subscription = new Subscription
        {
            Discounts = null,
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem
                    {
                        Plan = new Plan
                        {
                            ProductId = "product_123"
                        }
                    }
                ]
            }
        };

        sutProvider.GetDependency<IGlobalSettings>().SelfHosted.Returns(false);
        sutProvider.GetDependency<IOptions<BillingCapabilitySettings>>().Value
            .Returns(new BillingCapabilitySettings());
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id)
            .Returns(new OrganizationSeatCounts { Users = 20, Sponsored = 0 });

        sutProvider.GetDependency<ISubscriberService>()
            .GetCustomer(organization)
            .Returns(customer);

        sutProvider.GetDependency<ISubscriberService>()
            .GetSubscription(organization, Arg.Is<SubscriptionGetOptions>(options =>
                options.Expand.Contains("discounts.source.coupon.applies_to")))
            .Returns(subscription);

        sutProvider.GetDependency<IPricingClient>()
            .GetPlanOrThrow(organization.PlanType)
            .Returns(MockPlans.Get(organization.PlanType));

        var result = await sutProvider.Sut.Run(organization);

        Assert.NotNull(result);
        Assert.False(result.IsOnSecretsManagerStandalone);
        Assert.Equal(20, result.OrganizationOccupiedSeats);
    }

    [Theory, BitAutoData]
    public async Task Run_CouponDoesNotApplyToSubscriptionProducts_ReturnsFalseForStandaloneFlag(
        Organization organization,
        SutProvider<GetOrganizationMetadataQuery> sutProvider)
    {
        organization.GatewaySubscriptionId = "sub_123";
        organization.PlanType = PlanType.EnterpriseAnnually;

        var customer = new Customer();

        var subscription = new Subscription
        {
            Discounts =
            [
                new Discount
                {
                    Source = new DiscountSource { Coupon = new Coupon
                    {
                        Id = StripeConstants.CouponIDs.SecretsManagerStandalone,
                        AppliesTo = new CouponAppliesTo
                        {
                            Products = ["different_product_id"]
                        }
                    } }
                }
            ],
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem
                    {
                        Plan = new Plan
                        {
                            ProductId = "product_123"
                        }
                    }
                ]
            }
        };

        sutProvider.GetDependency<IGlobalSettings>().SelfHosted.Returns(false);
        sutProvider.GetDependency<IOptions<BillingCapabilitySettings>>().Value
            .Returns(new BillingCapabilitySettings());
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id)
            .Returns(new OrganizationSeatCounts { Users = 12, Sponsored = 0 });

        sutProvider.GetDependency<ISubscriberService>()
            .GetCustomer(organization)
            .Returns(customer);

        sutProvider.GetDependency<ISubscriberService>()
            .GetSubscription(organization, Arg.Is<SubscriptionGetOptions>(options =>
                options.Expand.Contains("discounts.source.coupon.applies_to")))
            .Returns(subscription);

        sutProvider.GetDependency<IPricingClient>()
            .GetPlanOrThrow(organization.PlanType)
            .Returns(MockPlans.Get(organization.PlanType));

        var result = await sutProvider.Sut.Run(organization);

        Assert.NotNull(result);
        Assert.False(result.IsOnSecretsManagerStandalone);
        Assert.Equal(12, result.OrganizationOccupiedSeats);
    }

    [Theory, BitAutoData]
    public async Task Run_PlanDoesNotSupportSecretsManager_ReturnsFalseForStandaloneFlag(
        Organization organization,
        SutProvider<GetOrganizationMetadataQuery> sutProvider)
    {
        organization.GatewaySubscriptionId = "sub_123";
        organization.PlanType = PlanType.FamiliesAnnually;

        var productId = "product_123";
        var customer = new Customer();

        var subscription = new Subscription
        {
            Discounts =
            [
                new Discount
                {
                    Source = new DiscountSource { Coupon = new Coupon
                    {
                        Id = StripeConstants.CouponIDs.SecretsManagerStandalone,
                        AppliesTo = new CouponAppliesTo
                        {
                            Products = [productId]
                        }
                    } }
                }
            ],
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem
                    {
                        Plan = new Plan
                        {
                            ProductId = productId
                        }
                    }
                ]
            }
        };

        sutProvider.GetDependency<IGlobalSettings>().SelfHosted.Returns(false);
        sutProvider.GetDependency<IOptions<BillingCapabilitySettings>>().Value
            .Returns(new BillingCapabilitySettings());
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id)
            .Returns(new OrganizationSeatCounts { Users = 8, Sponsored = 0 });

        sutProvider.GetDependency<ISubscriberService>()
            .GetCustomer(organization)
            .Returns(customer);

        sutProvider.GetDependency<ISubscriberService>()
            .GetSubscription(organization, Arg.Is<SubscriptionGetOptions>(options =>
                options.Expand.Contains("discounts.source.coupon.applies_to")))
            .Returns(subscription);

        sutProvider.GetDependency<IPricingClient>()
            .GetPlanOrThrow(organization.PlanType)
            .Returns(MockPlans.Get(organization.PlanType));

        var result = await sutProvider.Sut.Run(organization);

        Assert.NotNull(result);
        Assert.False(result.IsOnSecretsManagerStandalone);
        Assert.Equal(8, result.OrganizationOccupiedSeats);
    }

    [Theory, BitAutoData]
    public async Task Run_SubscriptionChangesBlocked_ReturnsMetadataWithBlockedFlag(
        Organization organization,
        SutProvider<GetOrganizationMetadataQuery> sutProvider)
    {
        var subscription = ArrangeSubscription(organization, sutProvider);

        sutProvider.GetDependency<ISubscriptionChangesBlockedQuery>()
            .Run(organization, subscription)
            .Returns(true);

        var result = await sutProvider.Sut.Run(organization);

        Assert.NotNull(result);
        Assert.True(result.SubscriptionChangesBlocked);
    }

    [Theory, BitAutoData]
    public async Task Run_SubscriptionChangesNotBlocked_ReturnsMetadataWithoutBlockedFlag(
        Organization organization,
        SutProvider<GetOrganizationMetadataQuery> sutProvider)
    {
        var subscription = ArrangeSubscription(organization, sutProvider);

        sutProvider.GetDependency<ISubscriptionChangesBlockedQuery>()
            .Run(organization, subscription)
            .Returns(false);

        var result = await sutProvider.Sut.Run(organization);

        Assert.NotNull(result);
        Assert.False(result.SubscriptionChangesBlocked);
    }

    [Theory, BitAutoData]
    public async Task Run_WithSubscription_FetchesSubscriptionWithScheduleExpanded(
        Organization organization,
        SutProvider<GetOrganizationMetadataQuery> sutProvider)
    {
        ArrangeSubscription(organization, sutProvider);

        await sutProvider.Sut.Run(organization);

        await sutProvider.GetDependency<ISubscriberService>().Received(1)
            .GetSubscription(organization, Arg.Is<SubscriptionGetOptions>(options =>
                options.Expand.Contains("schedule")));
    }

    private static Subscription ArrangeSubscription(
        Organization organization,
        SutProvider<GetOrganizationMetadataQuery> sutProvider)
    {
        organization.GatewaySubscriptionId = "sub_123";
        organization.PlanType = PlanType.TeamsAnnually;

        var subscription = new Subscription
        {
            Items = new StripeList<SubscriptionItem>
            {
                Data = [new SubscriptionItem { Plan = new Plan { ProductId = "product_123" } }]
            }
        };

        sutProvider.GetDependency<IGlobalSettings>().SelfHosted.Returns(false);
        sutProvider.GetDependency<IOptions<BillingCapabilitySettings>>().Value
            .Returns(new BillingCapabilitySettings());
        sutProvider.GetDependency<IOrganizationRepository>()
            .GetOccupiedSeatCountByOrganizationIdAsync(organization.Id)
            .Returns(new OrganizationSeatCounts { Users = 10, Sponsored = 0 });

        sutProvider.GetDependency<ISubscriberService>()
            .GetCustomer(organization)
            .Returns(new Customer());

        sutProvider.GetDependency<ISubscriberService>()
            .GetSubscription(organization, Arg.Any<SubscriptionGetOptions>())
            .Returns(subscription);

        sutProvider.GetDependency<IPricingClient>()
            .GetPlanOrThrow(organization.PlanType)
            .Returns(MockPlans.Get(organization.PlanType));

        return subscription;
    }
}
