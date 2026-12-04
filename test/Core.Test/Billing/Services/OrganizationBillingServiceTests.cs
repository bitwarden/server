using Bit.Core.AdminConsole.AbilitiesCache;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.Billing.Constants;
using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Models.Sales;
using Bit.Core.Billing.Organizations;
using Bit.Core.Billing.Organizations.Models;
using Bit.Core.Billing.Organizations.Services;
using Bit.Core.Billing.Payment.Queries;
using Bit.Core.Billing.Pricing;
using Bit.Core.Billing.Services;
using Bit.Core.Billing.Subscriptions.Schedules;
using Bit.Core.Entities;
using Bit.Core.Exceptions;
using Bit.Core.Repositories;
using Bit.Core.Test.Billing.Mocks;
using Bit.Test.Common.AutoFixture;
using Bit.Test.Common.AutoFixture.Attributes;
using NSubstitute;
using Stripe;
using Xunit;

namespace Bit.Core.Test.Billing.Services;

[SutProviderCustomize]
public class OrganizationBillingServiceTests
{

    #region Finalize - Trial Settings

    [Theory, BitAutoData]
    public async Task NoPaymentMethodAndTrialPeriod_SetsMissingPaymentMethodCancelBehavior(
        Organization organization,
        User owner,
        SutProvider<OrganizationBillingService> sutProvider)
    {
        // Arrange
        var plan = MockPlans.Get(PlanType.TeamsAnnually);
        organization.PlanType = PlanType.TeamsAnnually;
        organization.GatewayCustomerId = "cus_test123";
        organization.GatewaySubscriptionId = null;

        var subscriptionSetup = new SubscriptionSetup
        {
            PlanType = PlanType.TeamsAnnually,
            PasswordManagerOptions = new SubscriptionSetup.PasswordManager
            {
                Seats = 5,
                Storage = null,
                PremiumAccess = false
            },
            SecretsManagerOptions = null,
            SkipTrial = false
        };

        var sale = new OrganizationSale
        {
            Organization = organization,
            SubscriptionSetup = subscriptionSetup,
            Owner = owner
        };

        sutProvider.GetDependency<IPricingClient>()
            .GetPlanOrThrow(PlanType.TeamsAnnually)
            .Returns(plan);

        sutProvider.GetDependency<IHasPaymentMethodQuery>()
            .Run(organization)
            .Returns(false);

        var customer = new Customer
        {
            Id = "cus_test123",
            Tax = new CustomerTax { AutomaticTax = StripeConstants.AutomaticTaxStatus.Supported }
        };

        sutProvider.GetDependency<ISubscriberService>()
            .GetCustomerOrThrow(organization, Arg.Any<CustomerGetOptions>())
            .Returns(customer);

        SubscriptionCreateOptions capturedOptions = null;
        sutProvider.GetDependency<IStripeAdapter>()
            .CreateSubscriptionAsync(Arg.Do<SubscriptionCreateOptions>(options => capturedOptions = options))
            .Returns(new Subscription
            {
                Id = "sub_test123",
                Status = StripeConstants.SubscriptionStatus.Trialing
            });

        sutProvider.GetDependency<IOrganizationRepository>()
            .ReplaceAsync(organization)
            .Returns(Task.CompletedTask);

        // Act
        await sutProvider.Sut.Finalize(sale);

        // Assert
        await sutProvider.GetDependency<IStripeAdapter>()
            .Received(1)
            .CreateSubscriptionAsync(Arg.Any<SubscriptionCreateOptions>());

        Assert.NotNull(capturedOptions);
        Assert.Equal(7, capturedOptions.TrialPeriodDays);
        Assert.NotNull(capturedOptions.TrialSettings);
        Assert.NotNull(capturedOptions.TrialSettings.EndBehavior);
        Assert.Equal("cancel", capturedOptions.TrialSettings.EndBehavior.MissingPaymentMethod);

        await sutProvider.GetDependency<IOrganizationAbilityCacheService>()
            .Received(1)
            .UpsertOrganizationAbilityAsync(organization);
        Assert.True(organization.Enabled);
    }

    // Literal strings on purpose: the initiation path sentence must match the clients-repo
    // InitiationPath enum, and the metadata values are persisted in Stripe — changing either
    // should fail this test.
    [Theory]
    [BitAutoData("Password Manager trial from marketing website", "marketing-initiated")]
    [BitAutoData("Secrets Manager trial from marketing website", "marketing-initiated")]
    [BitAutoData("Sales assisted trial from admin portal", "sales-assisted")]
    [BitAutoData("New organization creation in-product", "product-initiated")]
    [BitAutoData((string?)null, "product-initiated")]
    public async Task Finalize_SetsTrialInitiationPathMetadata(
        string? initiationPath,
        string expectedMetadataValue,
        Organization organization,
        User owner,
        SutProvider<OrganizationBillingService> sutProvider)
    {
        // Arrange
        var plan = MockPlans.Get(PlanType.TeamsAnnually);
        organization.PlanType = PlanType.TeamsAnnually;
        organization.GatewayCustomerId = "cus_test123";
        organization.GatewaySubscriptionId = null;

        var subscriptionSetup = new SubscriptionSetup
        {
            PlanType = PlanType.TeamsAnnually,
            PasswordManagerOptions = new SubscriptionSetup.PasswordManager
            {
                Seats = 5,
                Storage = null,
                PremiumAccess = false
            },
            SecretsManagerOptions = null,
            SkipTrial = false,
            InitiationPath = initiationPath
        };

        var sale = new OrganizationSale
        {
            Organization = organization,
            SubscriptionSetup = subscriptionSetup,
            Owner = owner
        };

        sutProvider.GetDependency<IPricingClient>()
            .GetPlanOrThrow(PlanType.TeamsAnnually)
            .Returns(plan);

        sutProvider.GetDependency<IHasPaymentMethodQuery>()
            .Run(organization)
            .Returns(false);

        var customer = new Customer
        {
            Id = "cus_test123",
            Tax = new CustomerTax { AutomaticTax = StripeConstants.AutomaticTaxStatus.Supported }
        };

        sutProvider.GetDependency<ISubscriberService>()
            .GetCustomerOrThrow(organization, Arg.Any<CustomerGetOptions>())
            .Returns(customer);

        SubscriptionCreateOptions capturedOptions = null;
        sutProvider.GetDependency<IStripeAdapter>()
            .CreateSubscriptionAsync(Arg.Do<SubscriptionCreateOptions>(options => capturedOptions = options))
            .Returns(new Subscription
            {
                Id = "sub_test123",
                Status = StripeConstants.SubscriptionStatus.Trialing
            });

        sutProvider.GetDependency<IOrganizationRepository>()
            .ReplaceAsync(organization)
            .Returns(Task.CompletedTask);

        // Act
        await sutProvider.Sut.Finalize(sale);

        // Assert
        Assert.NotNull(capturedOptions);
        Assert.Equal(expectedMetadataValue, capturedOptions.Metadata["trialInitiationPath"]);
    }

    [Theory, BitAutoData]
    public async Task NoPaymentMethodButNoTrial_DoesNotSetMissingPaymentMethodBehavior(
        Organization organization,
        User owner,
        SutProvider<OrganizationBillingService> sutProvider)
    {
        // Arrange
        var plan = MockPlans.Get(PlanType.TeamsAnnually);
        organization.PlanType = PlanType.TeamsAnnually;
        organization.GatewayCustomerId = "cus_test123";
        organization.GatewaySubscriptionId = null;

        var subscriptionSetup = new SubscriptionSetup
        {
            PlanType = PlanType.TeamsAnnually,
            PasswordManagerOptions = new SubscriptionSetup.PasswordManager
            {
                Seats = 5,
                Storage = null,
                PremiumAccess = false
            },
            SecretsManagerOptions = null,
            SkipTrial = true // This will result in TrialPeriodDays = 0
        };

        var sale = new OrganizationSale
        {
            Organization = organization,
            SubscriptionSetup = subscriptionSetup,
            Owner = owner
        };

        sutProvider.GetDependency<IPricingClient>()
            .GetPlanOrThrow(PlanType.TeamsAnnually)
            .Returns(plan);

        sutProvider.GetDependency<IHasPaymentMethodQuery>()
            .Run(organization)
            .Returns(false);

        var customer = new Customer
        {
            Id = "cus_test123",
            Tax = new CustomerTax { AutomaticTax = StripeConstants.AutomaticTaxStatus.Supported }
        };

        sutProvider.GetDependency<ISubscriberService>()
            .GetCustomerOrThrow(organization, Arg.Any<CustomerGetOptions>())
            .Returns(customer);

        SubscriptionCreateOptions capturedOptions = null;
        sutProvider.GetDependency<IStripeAdapter>()
            .CreateSubscriptionAsync(Arg.Do<SubscriptionCreateOptions>(options => capturedOptions = options))
            .Returns(new Subscription
            {
                Id = "sub_test123",
                Status = StripeConstants.SubscriptionStatus.Active
            });

        sutProvider.GetDependency<IOrganizationRepository>()
            .ReplaceAsync(organization)
            .Returns(Task.CompletedTask);

        // Act
        await sutProvider.Sut.Finalize(sale);

        // Assert
        await sutProvider.GetDependency<IStripeAdapter>()
            .Received(1)
            .CreateSubscriptionAsync(Arg.Any<SubscriptionCreateOptions>());

        Assert.NotNull(capturedOptions);
        Assert.Equal(0, capturedOptions.TrialPeriodDays);
        Assert.Null(capturedOptions.TrialSettings);
    }

    [Theory, BitAutoData]
    public async Task HasPaymentMethodAndTrialPeriod_DoesNotSetMissingPaymentMethodBehavior(
        Organization organization,
        User owner,
        SutProvider<OrganizationBillingService> sutProvider)
    {
        // Arrange
        var plan = MockPlans.Get(PlanType.TeamsAnnually);
        organization.PlanType = PlanType.TeamsAnnually;
        organization.GatewayCustomerId = "cus_test123";
        organization.GatewaySubscriptionId = null;

        var subscriptionSetup = new SubscriptionSetup
        {
            PlanType = PlanType.TeamsAnnually,
            PasswordManagerOptions = new SubscriptionSetup.PasswordManager
            {
                Seats = 5,
                Storage = null,
                PremiumAccess = false
            },
            SecretsManagerOptions = null,
            SkipTrial = false
        };

        var sale = new OrganizationSale
        {
            Organization = organization,
            SubscriptionSetup = subscriptionSetup,
            Owner = owner
        };

        sutProvider.GetDependency<IPricingClient>()
            .GetPlanOrThrow(PlanType.TeamsAnnually)
            .Returns(plan);

        sutProvider.GetDependency<IHasPaymentMethodQuery>()
            .Run(organization)
            .Returns(true); // Has payment method

        var customer = new Customer
        {
            Id = "cus_test123",
            Tax = new CustomerTax { AutomaticTax = StripeConstants.AutomaticTaxStatus.Supported }
        };

        sutProvider.GetDependency<ISubscriberService>()
            .GetCustomerOrThrow(organization, Arg.Any<CustomerGetOptions>())
            .Returns(customer);

        SubscriptionCreateOptions capturedOptions = null;
        sutProvider.GetDependency<IStripeAdapter>()
            .CreateSubscriptionAsync(Arg.Do<SubscriptionCreateOptions>(options => capturedOptions = options))
            .Returns(new Subscription
            {
                Id = "sub_test123",
                Status = StripeConstants.SubscriptionStatus.Trialing
            });

        sutProvider.GetDependency<IOrganizationRepository>()
            .ReplaceAsync(organization)
            .Returns(Task.CompletedTask);

        // Act
        await sutProvider.Sut.Finalize(sale);

        // Assert
        await sutProvider.GetDependency<IStripeAdapter>()
            .Received(1)
            .CreateSubscriptionAsync(Arg.Any<SubscriptionCreateOptions>());

        Assert.NotNull(capturedOptions);
        Assert.Equal(7, capturedOptions.TrialPeriodDays);
        Assert.Null(capturedOptions.TrialSettings);
    }

    #endregion

    #region Finalize - Coupon Validation

    [Theory, BitAutoData]
    public async Task Finalize_WithValidCoupon_SuccessfullyCreatesSubscription(
        Organization organization,
        User owner,
        SutProvider<OrganizationBillingService> sutProvider)
    {
        // Arrange
        var plan = MockPlans.Get(PlanType.FamiliesAnnually);
        organization.PlanType = PlanType.FamiliesAnnually;
        organization.GatewayCustomerId = "cus_test123";
        organization.GatewaySubscriptionId = null;

        var customerSetup = new CustomerSetup
        {
            DiscountCoupons = ["VALID_COUPON"]
        };

        var subscriptionSetup = new SubscriptionSetup
        {
            PlanType = PlanType.FamiliesAnnually,
            PasswordManagerOptions = new SubscriptionSetup.PasswordManager
            {
                Seats = 5,
                Storage = null,
                PremiumAccess = false
            },
            SecretsManagerOptions = null,
            SkipTrial = false
        };

        var sale = new OrganizationSale
        {
            Organization = organization,
            CustomerSetup = customerSetup,
            SubscriptionSetup = subscriptionSetup,
            Owner = owner
        };

        sutProvider.GetDependency<IPricingClient>()
            .GetPlanOrThrow(PlanType.FamiliesAnnually)
            .Returns(plan);

        sutProvider.GetDependency<ISubscriptionDiscountService>()
            .ValidateDiscountEligibilityForUserAsync(
                owner,
                Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "VALID_COUPON" })),
                DiscountTierType.Families)
            .Returns(true);

        sutProvider.GetDependency<IHasPaymentMethodQuery>()
            .Run(organization)
            .Returns(true);

        var customer = new Customer
        {
            Id = "cus_test123",
            Tax = new CustomerTax { AutomaticTax = StripeConstants.AutomaticTaxStatus.Supported }
        };

        sutProvider.GetDependency<ISubscriberService>()
            .GetCustomerOrThrow(organization, Arg.Any<CustomerGetOptions>())
            .Returns(customer);

        sutProvider.GetDependency<IStripeAdapter>()
            .CreateSubscriptionAsync(Arg.Any<SubscriptionCreateOptions>())
            .Returns(new Subscription
            {
                Id = "sub_test123",
                Status = StripeConstants.SubscriptionStatus.Active
            });

        sutProvider.GetDependency<IOrganizationRepository>()
            .ReplaceAsync(organization)
            .Returns(Task.CompletedTask);

        // Act
        await sutProvider.Sut.Finalize(sale);

        // Assert
        await sutProvider.GetDependency<ISubscriptionDiscountService>()
            .Received(1)
            .ValidateDiscountEligibilityForUserAsync(
                owner,
                Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "VALID_COUPON" })),
                DiscountTierType.Families);

        await sutProvider.GetDependency<IStripeAdapter>()
            .Received(1)
            .CreateSubscriptionAsync(Arg.Is<SubscriptionCreateOptions>(opts =>
                opts.Discounts != null && opts.Discounts.Count == 1 && opts.Discounts[0].Coupon == "VALID_COUPON"));
    }

    [Theory, BitAutoData]
    public async Task Finalize_WithInvalidCoupon_ThrowsBadRequestException(
        Organization organization,
        User owner,
        SutProvider<OrganizationBillingService> sutProvider)
    {
        // Arrange
        var plan = MockPlans.Get(PlanType.FamiliesAnnually);
        organization.PlanType = PlanType.FamiliesAnnually;
        organization.GatewayCustomerId = "cus_test123";
        organization.GatewaySubscriptionId = null;

        var customerSetup = new CustomerSetup
        {
            DiscountCoupons = ["INVALID_COUPON"]
        };

        var subscriptionSetup = new SubscriptionSetup
        {
            PlanType = PlanType.FamiliesAnnually,
            PasswordManagerOptions = new SubscriptionSetup.PasswordManager
            {
                Seats = 5,
                Storage = null,
                PremiumAccess = false
            },
            SecretsManagerOptions = null,
            SkipTrial = false
        };

        var sale = new OrganizationSale
        {
            Organization = organization,
            CustomerSetup = customerSetup,
            SubscriptionSetup = subscriptionSetup,
            Owner = owner
        };

        sutProvider.GetDependency<IPricingClient>()
            .GetPlanOrThrow(PlanType.FamiliesAnnually)
            .Returns(plan);

        // Return false to simulate invalid coupon
        sutProvider.GetDependency<ISubscriptionDiscountService>()
            .ValidateDiscountEligibilityForUserAsync(
                owner,
                Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "INVALID_COUPON" })),
                DiscountTierType.Families)
            .Returns(false);

        sutProvider.GetDependency<IHasPaymentMethodQuery>()
            .Run(organization)
            .Returns(true);

        var customer = new Customer
        {
            Id = "cus_test123",
            Tax = new CustomerTax { AutomaticTax = StripeConstants.AutomaticTaxStatus.Supported }
        };

        sutProvider.GetDependency<ISubscriberService>()
            .GetCustomerOrThrow(organization, Arg.Any<CustomerGetOptions>())
            .Returns(customer);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.Finalize(sale));
        Assert.Equal("Discount expired. Please review your cart total and try again", exception.Message);

        await sutProvider.GetDependency<ISubscriptionDiscountService>()
            .Received(1)
            .ValidateDiscountEligibilityForUserAsync(
                owner,
                Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "INVALID_COUPON" })),
                DiscountTierType.Families);

        // Verify subscription was NOT created
        await sutProvider.GetDependency<IStripeAdapter>()
            .DidNotReceive()
            .CreateSubscriptionAsync(Arg.Any<SubscriptionCreateOptions>());
    }

    [Theory, BitAutoData]
    public async Task Finalize_WithNullCoupon_SkipsValidation(
        Organization organization,
        User owner,
        SutProvider<OrganizationBillingService> sutProvider)
    {
        // Arrange
        var plan = MockPlans.Get(PlanType.TeamsAnnually);
        organization.PlanType = PlanType.TeamsAnnually;
        organization.GatewayCustomerId = "cus_test123";
        organization.GatewaySubscriptionId = null;

        var customerSetup = new CustomerSetup
        {
            DiscountCoupons = null
        };

        var subscriptionSetup = new SubscriptionSetup
        {
            PlanType = PlanType.TeamsAnnually,
            PasswordManagerOptions = new SubscriptionSetup.PasswordManager
            {
                Seats = 5,
                Storage = null,
                PremiumAccess = false
            },
            SecretsManagerOptions = null,
            SkipTrial = false
        };

        var sale = new OrganizationSale
        {
            Organization = organization,
            CustomerSetup = customerSetup,
            SubscriptionSetup = subscriptionSetup,
            Owner = owner
        };

        sutProvider.GetDependency<IPricingClient>()
            .GetPlanOrThrow(PlanType.TeamsAnnually)
            .Returns(plan);

        sutProvider.GetDependency<IHasPaymentMethodQuery>()
            .Run(organization)
            .Returns(true);

        var customer = new Customer
        {
            Id = "cus_test123",
            Tax = new CustomerTax { AutomaticTax = StripeConstants.AutomaticTaxStatus.Supported }
        };

        sutProvider.GetDependency<ISubscriberService>()
            .GetCustomerOrThrow(organization, Arg.Any<CustomerGetOptions>())
            .Returns(customer);

        sutProvider.GetDependency<IStripeAdapter>()
            .CreateSubscriptionAsync(Arg.Any<SubscriptionCreateOptions>())
            .Returns(new Subscription
            {
                Id = "sub_test123",
                Status = StripeConstants.SubscriptionStatus.Active
            });

        sutProvider.GetDependency<IOrganizationRepository>()
            .ReplaceAsync(organization)
            .Returns(Task.CompletedTask);

        // Act
        await sutProvider.Sut.Finalize(sale);

        // Assert - Validation should NOT be called
        await sutProvider.GetDependency<ISubscriptionDiscountService>()
            .DidNotReceive()
            .ValidateDiscountEligibilityForUserAsync(Arg.Any<User>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<DiscountTierType>());

        // Subscription should still be created
        await sutProvider.GetDependency<IStripeAdapter>()
            .Received(1)
            .CreateSubscriptionAsync(Arg.Any<SubscriptionCreateOptions>());
    }

    [Theory, BitAutoData]
    public async Task Finalize_WithCouponOutsideDateRange_ThrowsBadRequestException(
        Organization organization,
        User owner,
        SutProvider<OrganizationBillingService> sutProvider)
    {
        // Arrange
        var plan = MockPlans.Get(PlanType.FamiliesAnnually);
        organization.PlanType = PlanType.FamiliesAnnually;
        organization.GatewayCustomerId = "cus_test123";
        organization.GatewaySubscriptionId = null;

        var customerSetup = new CustomerSetup
        {
            DiscountCoupons = ["EXPIRED_COUPON"]
        };

        var subscriptionSetup = new SubscriptionSetup
        {
            PlanType = PlanType.FamiliesAnnually,
            PasswordManagerOptions = new SubscriptionSetup.PasswordManager
            {
                Seats = 5,
                Storage = null,
                PremiumAccess = false
            },
            SecretsManagerOptions = null,
            SkipTrial = false
        };

        var sale = new OrganizationSale
        {
            Organization = organization,
            CustomerSetup = customerSetup,
            SubscriptionSetup = subscriptionSetup,
            Owner = owner
        };

        sutProvider.GetDependency<IPricingClient>()
            .GetPlanOrThrow(PlanType.FamiliesAnnually)
            .Returns(plan);

        // Return false to simulate expired coupon (outside valid date range)
        sutProvider.GetDependency<ISubscriptionDiscountService>()
            .ValidateDiscountEligibilityForUserAsync(
                owner,
                Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "EXPIRED_COUPON" })),
                DiscountTierType.Families)
            .Returns(false);

        sutProvider.GetDependency<IHasPaymentMethodQuery>()
            .Run(organization)
            .Returns(true);

        var customer = new Customer
        {
            Id = "cus_test123",
            Tax = new CustomerTax { AutomaticTax = StripeConstants.AutomaticTaxStatus.Supported }
        };

        sutProvider.GetDependency<ISubscriberService>()
            .GetCustomerOrThrow(organization, Arg.Any<CustomerGetOptions>())
            .Returns(customer);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.Finalize(sale));
        Assert.Equal("Discount expired. Please review your cart total and try again", exception.Message);

        await sutProvider.GetDependency<ISubscriptionDiscountService>()
            .Received(1)
            .ValidateDiscountEligibilityForUserAsync(
                owner,
                Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "EXPIRED_COUPON" })),
                DiscountTierType.Families);

        // Verify subscription was NOT created
        await sutProvider.GetDependency<IStripeAdapter>()
            .DidNotReceive()
            .CreateSubscriptionAsync(Arg.Any<SubscriptionCreateOptions>());
    }

    [Theory, BitAutoData]
    public async Task Finalize_WithMultipleValidCoupons_AppliesAllToSubscription(
        Organization organization,
        User owner,
        SutProvider<OrganizationBillingService> sutProvider)
    {
        // Arrange
        var plan = MockPlans.Get(PlanType.FamiliesAnnually);
        organization.PlanType = PlanType.FamiliesAnnually;
        organization.GatewayCustomerId = "cus_test123";
        organization.GatewaySubscriptionId = null;

        var customerSetup = new CustomerSetup
        {
            DiscountCoupons = ["COUPON_ONE", "COUPON_TWO"]
        };

        var subscriptionSetup = new SubscriptionSetup
        {
            PlanType = PlanType.FamiliesAnnually,
            PasswordManagerOptions = new SubscriptionSetup.PasswordManager
            {
                Seats = 5,
                Storage = null,
                PremiumAccess = false
            },
            SecretsManagerOptions = null,
            SkipTrial = false
        };

        var sale = new OrganizationSale
        {
            Organization = organization,
            CustomerSetup = customerSetup,
            SubscriptionSetup = subscriptionSetup,
            Owner = owner
        };

        sutProvider.GetDependency<IPricingClient>()
            .GetPlanOrThrow(PlanType.FamiliesAnnually)
            .Returns(plan);

        sutProvider.GetDependency<ISubscriptionDiscountService>()
            .ValidateDiscountEligibilityForUserAsync(
                owner,
                Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "COUPON_ONE", "COUPON_TWO" })),
                DiscountTierType.Families)
            .Returns(true);

        sutProvider.GetDependency<IHasPaymentMethodQuery>()
            .Run(organization)
            .Returns(true);

        var customer = new Customer
        {
            Id = "cus_test123",
            Tax = new CustomerTax { AutomaticTax = StripeConstants.AutomaticTaxStatus.Supported }
        };

        sutProvider.GetDependency<ISubscriberService>()
            .GetCustomerOrThrow(organization, Arg.Any<CustomerGetOptions>())
            .Returns(customer);

        sutProvider.GetDependency<IStripeAdapter>()
            .CreateSubscriptionAsync(Arg.Any<SubscriptionCreateOptions>())
            .Returns(new Subscription
            {
                Id = "sub_test123",
                Status = StripeConstants.SubscriptionStatus.Active
            });

        sutProvider.GetDependency<IOrganizationRepository>()
            .ReplaceAsync(organization)
            .Returns(Task.CompletedTask);

        // Act
        await sutProvider.Sut.Finalize(sale);

        // Assert
        await sutProvider.GetDependency<ISubscriptionDiscountService>()
            .Received(1)
            .ValidateDiscountEligibilityForUserAsync(
                owner,
                Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "COUPON_ONE", "COUPON_TWO" })),
                DiscountTierType.Families);

        await sutProvider.GetDependency<IStripeAdapter>()
            .Received(1)
            .CreateSubscriptionAsync(Arg.Is<SubscriptionCreateOptions>(opts =>
                opts.Discounts != null &&
                opts.Discounts.Count == 2 &&
                opts.Discounts.Any(d => d.Coupon == "COUPON_ONE") &&
                opts.Discounts.Any(d => d.Coupon == "COUPON_TWO")));
    }

    [Theory, BitAutoData]
    public async Task Finalize_WithOneInvalidCoupon_ThrowsBadRequestException(
        Organization organization,
        User owner,
        SutProvider<OrganizationBillingService> sutProvider)
    {
        // Arrange
        var plan = MockPlans.Get(PlanType.FamiliesAnnually);
        organization.PlanType = PlanType.FamiliesAnnually;
        organization.GatewayCustomerId = "cus_test123";
        organization.GatewaySubscriptionId = null;

        var customerSetup = new CustomerSetup
        {
            DiscountCoupons = ["VALID_COUPON", "INVALID_COUPON"]
        };

        var subscriptionSetup = new SubscriptionSetup
        {
            PlanType = PlanType.FamiliesAnnually,
            PasswordManagerOptions = new SubscriptionSetup.PasswordManager
            {
                Seats = 5,
                Storage = null,
                PremiumAccess = false
            },
            SecretsManagerOptions = null,
            SkipTrial = false
        };

        var sale = new OrganizationSale
        {
            Organization = organization,
            CustomerSetup = customerSetup,
            SubscriptionSetup = subscriptionSetup,
            Owner = owner
        };

        sutProvider.GetDependency<IPricingClient>()
            .GetPlanOrThrow(PlanType.FamiliesAnnually)
            .Returns(plan);

        sutProvider.GetDependency<ISubscriptionDiscountService>()
            .ValidateDiscountEligibilityForUserAsync(
                owner,
                Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "VALID_COUPON", "INVALID_COUPON" })),
                DiscountTierType.Families)
            .Returns(false);

        sutProvider.GetDependency<IHasPaymentMethodQuery>()
            .Run(organization)
            .Returns(true);

        var customer = new Customer
        {
            Id = "cus_test123",
            Tax = new CustomerTax { AutomaticTax = StripeConstants.AutomaticTaxStatus.Supported }
        };

        sutProvider.GetDependency<ISubscriberService>()
            .GetCustomerOrThrow(organization, Arg.Any<CustomerGetOptions>())
            .Returns(customer);

        // Act & Assert
        var exception = await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.Finalize(sale));
        Assert.Equal("Discount expired. Please review your cart total and try again", exception.Message);

        // Verify subscription was NOT created
        await sutProvider.GetDependency<IStripeAdapter>()
            .DidNotReceive()
            .CreateSubscriptionAsync(Arg.Any<SubscriptionCreateOptions>());
    }

    [Theory, BitAutoData]
    public async Task Finalize_WithSMTrialSystemCoupon_AppliesSmStandaloneToSubscription(
        Organization organization,
        User owner,
        SutProvider<OrganizationBillingService> sutProvider)
    {
        organization.PlanType = PlanType.TeamsAnnually;
        organization.GatewayCustomerId = "cus_test123";
        organization.GatewaySubscriptionId = null;

        var customerSetup = new CustomerSetup
        {
            SystemCoupons = [StripeConstants.CouponIDs.SecretsManagerStandalone],
            DiscountCoupons = null
        };

        var subscriptionSetup = new SubscriptionSetup
        {
            PlanType = PlanType.TeamsAnnually,
            PasswordManagerOptions = new SubscriptionSetup.PasswordManager { Seats = 5 },
            SecretsManagerOptions = null,
            SkipTrial = false
        };

        var sale = new OrganizationSale
        {
            Organization = organization,
            CustomerSetup = customerSetup,
            SubscriptionSetup = subscriptionSetup,
            Owner = owner
        };

        var plan = MockPlans.Get(PlanType.TeamsAnnually);
        sutProvider.GetDependency<IPricingClient>()
            .GetPlanOrThrow(PlanType.TeamsAnnually)
            .Returns(plan);

        sutProvider.GetDependency<IHasPaymentMethodQuery>()
            .Run(organization)
            .Returns(true);

        var customer = new Customer
        {
            Id = "cus_test123",
            Tax = new CustomerTax { AutomaticTax = StripeConstants.AutomaticTaxStatus.Supported }
        };

        sutProvider.GetDependency<ISubscriberService>()
            .GetCustomerOrThrow(organization, Arg.Any<CustomerGetOptions>())
            .Returns(customer);

        sutProvider.GetDependency<IStripeAdapter>()
            .CreateSubscriptionAsync(Arg.Any<SubscriptionCreateOptions>())
            .Returns(new Subscription
            {
                Id = "sub_test123",
                Status = StripeConstants.SubscriptionStatus.Active
            });

        await sutProvider.Sut.Finalize(sale);

        await sutProvider.GetDependency<ISubscriptionDiscountService>()
            .DidNotReceive()
            .ValidateDiscountEligibilityForUserAsync(
                Arg.Any<User>(),
                Arg.Any<IReadOnlyList<string>>(),
                Arg.Any<DiscountTierType>());

        await sutProvider.GetDependency<IStripeAdapter>()
            .Received(1)
            .CreateSubscriptionAsync(Arg.Is<SubscriptionCreateOptions>(opts =>
                opts.Discounts != null &&
                opts.Discounts.Count == 1 &&
                opts.Discounts[0].Coupon == StripeConstants.CouponIDs.SecretsManagerStandalone));
    }

    [Theory, BitAutoData]
    public async Task Finalize_WithBothSystemCouponsAndDiscountCoupons_ThrowsBadRequestException(
        Organization organization,
        User owner,
        SutProvider<OrganizationBillingService> sutProvider)
    {
        organization.PlanType = PlanType.FamiliesAnnually;
        organization.GatewayCustomerId = null;
        organization.GatewaySubscriptionId = null;

        var customerSetup = new CustomerSetup
        {
            SystemCoupons = [StripeConstants.CouponIDs.SecretsManagerStandalone],
            DiscountCoupons = ["DISCOUNT_COUPON"]
        };

        var subscriptionSetup = new SubscriptionSetup
        {
            PlanType = PlanType.FamiliesAnnually,
            PasswordManagerOptions = new SubscriptionSetup.PasswordManager { Seats = 5 },
            SecretsManagerOptions = null,
            SkipTrial = false
        };

        var sale = new OrganizationSale
        {
            Organization = organization,
            CustomerSetup = customerSetup,
            SubscriptionSetup = subscriptionSetup,
            Owner = owner
        };

        await Assert.ThrowsAsync<BadRequestException>(() => sutProvider.Sut.Finalize(sale));

        await sutProvider.GetDependency<IStripeAdapter>()
            .DidNotReceive()
            .CreateSubscriptionAsync(Arg.Any<SubscriptionCreateOptions>());
    }

    [Theory, BitAutoData]
    public async Task Finalize_WithDiscountCouponsOnFamiliesPlan_ValidatesAndApplies(
        Organization organization,
        User owner,
        SutProvider<OrganizationBillingService> sutProvider)
    {
        organization.PlanType = PlanType.FamiliesAnnually;
        organization.GatewayCustomerId = "cus_test123";
        organization.GatewaySubscriptionId = null;

        var customerSetup = new CustomerSetup
        {
            SystemCoupons = null,
            DiscountCoupons = ["DISCOUNT_COUPON"]
        };

        var subscriptionSetup = new SubscriptionSetup
        {
            PlanType = PlanType.FamiliesAnnually,
            PasswordManagerOptions = new SubscriptionSetup.PasswordManager { Seats = 5 },
            SecretsManagerOptions = null,
            SkipTrial = false
        };

        var sale = new OrganizationSale
        {
            Organization = organization,
            CustomerSetup = customerSetup,
            SubscriptionSetup = subscriptionSetup,
            Owner = owner
        };

        var plan = MockPlans.Get(PlanType.FamiliesAnnually);
        sutProvider.GetDependency<IPricingClient>()
            .GetPlanOrThrow(PlanType.FamiliesAnnually)
            .Returns(plan);

        sutProvider.GetDependency<ISubscriptionDiscountService>()
            .ValidateDiscountEligibilityForUserAsync(
                owner,
                Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "DISCOUNT_COUPON" })),
                DiscountTierType.Families)
            .Returns(true);

        sutProvider.GetDependency<IHasPaymentMethodQuery>()
            .Run(organization)
            .Returns(true);

        var customer = new Customer
        {
            Id = "cus_test123",
            Tax = new CustomerTax { AutomaticTax = StripeConstants.AutomaticTaxStatus.Supported }
        };

        sutProvider.GetDependency<ISubscriberService>()
            .GetCustomerOrThrow(organization, Arg.Any<CustomerGetOptions>())
            .Returns(customer);

        sutProvider.GetDependency<IStripeAdapter>()
            .CreateSubscriptionAsync(Arg.Any<SubscriptionCreateOptions>())
            .Returns(new Subscription
            {
                Id = "sub_test123",
                Status = StripeConstants.SubscriptionStatus.Active
            });

        await sutProvider.Sut.Finalize(sale);

        await sutProvider.GetDependency<ISubscriptionDiscountService>()
            .Received(1)
            .ValidateDiscountEligibilityForUserAsync(
                owner,
                Arg.Is<IReadOnlyList<string>>(a => a.SequenceEqual(new[] { "DISCOUNT_COUPON" })),
                DiscountTierType.Families);

        await sutProvider.GetDependency<IStripeAdapter>()
            .Received(1)
            .CreateSubscriptionAsync(Arg.Is<SubscriptionCreateOptions>(opts =>
                opts.Discounts != null &&
                opts.Discounts.Count == 1 &&
                opts.Discounts[0].Coupon == "DISCOUNT_COUPON"));
    }

    [Theory, BitAutoData]
    public async Task Finalize_WithDiscountCouponsOnNonFamiliesPlan_CouponsAreIgnored(
        Organization organization,
        User owner,
        SutProvider<OrganizationBillingService> sutProvider)
    {
        organization.PlanType = PlanType.TeamsAnnually;
        organization.GatewayCustomerId = "cus_test123";
        organization.GatewaySubscriptionId = null;

        var customerSetup = new CustomerSetup
        {
            SystemCoupons = null,
            DiscountCoupons = ["DISCOUNT_COUPON"]
        };

        var subscriptionSetup = new SubscriptionSetup
        {
            PlanType = PlanType.TeamsAnnually,
            PasswordManagerOptions = new SubscriptionSetup.PasswordManager { Seats = 5 },
            SecretsManagerOptions = null,
            SkipTrial = false
        };

        var sale = new OrganizationSale
        {
            Organization = organization,
            CustomerSetup = customerSetup,
            SubscriptionSetup = subscriptionSetup,
            Owner = owner
        };

        var plan = MockPlans.Get(PlanType.TeamsAnnually);
        sutProvider.GetDependency<IPricingClient>()
            .GetPlanOrThrow(PlanType.TeamsAnnually)
            .Returns(plan);

        sutProvider.GetDependency<IHasPaymentMethodQuery>()
            .Run(organization)
            .Returns(true);

        var customer = new Customer
        {
            Id = "cus_test123",
            Tax = new CustomerTax { AutomaticTax = StripeConstants.AutomaticTaxStatus.Supported }
        };

        sutProvider.GetDependency<ISubscriberService>()
            .GetCustomerOrThrow(organization, Arg.Any<CustomerGetOptions>())
            .Returns(customer);

        sutProvider.GetDependency<IStripeAdapter>()
            .CreateSubscriptionAsync(Arg.Any<SubscriptionCreateOptions>())
            .Returns(new Subscription
            {
                Id = "sub_test123",
                Status = StripeConstants.SubscriptionStatus.Active
            });

        await sutProvider.Sut.Finalize(sale);

        await sutProvider.GetDependency<ISubscriptionDiscountService>()
            .DidNotReceive()
            .ValidateDiscountEligibilityForUserAsync(
                Arg.Any<User>(),
                Arg.Any<IReadOnlyList<string>>(),
                Arg.Any<DiscountTierType>());

        await sutProvider.GetDependency<IStripeAdapter>()
            .Received(1)
            .CreateSubscriptionAsync(Arg.Is<SubscriptionCreateOptions>(opts =>
                opts.Discounts == null || opts.Discounts.Count == 0));
    }

    #endregion

    [Theory, BitAutoData]
    public async Task UpdateOrganizationNameAndEmail_UpdatesStripeCustomer(
        Organization organization,
        SutProvider<OrganizationBillingService> sutProvider)
    {
        organization.Name = "Short name";

        CustomerUpdateOptions capturedOptions = null;
        sutProvider.GetDependency<IStripeAdapter>()
            .UpdateCustomerAsync(
                Arg.Is<string>(id => id == organization.GatewayCustomerId),
                Arg.Do<CustomerUpdateOptions>(options => capturedOptions = options))
            .Returns(new Customer());

        // Act
        await sutProvider.Sut.UpdateOrganizationNameAndEmail(organization);

        // Assert
        await sutProvider.GetDependency<IStripeAdapter>()
            .Received(1)
            .UpdateCustomerAsync(
                organization.GatewayCustomerId,
                Arg.Any<CustomerUpdateOptions>());

        Assert.NotNull(capturedOptions);
        Assert.Equal(organization.BillingEmail, capturedOptions.Email);
        Assert.Equal(organization.DisplayName(), capturedOptions.Description);
        Assert.NotNull(capturedOptions.InvoiceSettings);
        Assert.NotNull(capturedOptions.InvoiceSettings.CustomFields);
        Assert.Single(capturedOptions.InvoiceSettings.CustomFields);

        var customField = capturedOptions.InvoiceSettings.CustomFields.First();
        Assert.Equal(organization.SubscriberType(), customField.Name);
        Assert.Equal(organization.DisplayName(), customField.Value);
    }

    [Theory, BitAutoData]
    public async Task UpdateOrganizationNameAndEmail_WhenNameIsLong_UsesFullName(
        Organization organization,
        SutProvider<OrganizationBillingService> sutProvider)
    {
        // Arrange
        var longName = "This is a very long organization name that exceeds thirty characters";
        organization.Name = longName;

        CustomerUpdateOptions capturedOptions = null;
        sutProvider.GetDependency<IStripeAdapter>()
            .UpdateCustomerAsync(
                Arg.Is<string>(id => id == organization.GatewayCustomerId),
                Arg.Do<CustomerUpdateOptions>(options => capturedOptions = options))
            .Returns(new Customer());

        // Act
        await sutProvider.Sut.UpdateOrganizationNameAndEmail(organization);

        // Assert
        await sutProvider.GetDependency<IStripeAdapter>()
            .Received(1)
            .UpdateCustomerAsync(
                organization.GatewayCustomerId,
                Arg.Any<CustomerUpdateOptions>());

        Assert.NotNull(capturedOptions);
        Assert.NotNull(capturedOptions.InvoiceSettings);
        Assert.NotNull(capturedOptions.InvoiceSettings.CustomFields);

        var customField = capturedOptions.InvoiceSettings.CustomFields.First();
        Assert.Equal(longName, customField.Value);
    }

    [Theory, BitAutoData]
    public async Task UpdateOrganizationNameAndEmail_WhenGatewayCustomerIdIsNull_LogsWarningAndReturns(
        Organization organization,
        SutProvider<OrganizationBillingService> sutProvider)
    {
        // Arrange
        organization.GatewayCustomerId = null;
        organization.Name = "Test Organization";
        organization.BillingEmail = "billing@example.com";
        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();

        // Act
        await sutProvider.Sut.UpdateOrganizationNameAndEmail(organization);

        // Assert
        await stripeAdapter.DidNotReceive().UpdateCustomerAsync(
            Arg.Any<string>(),
            Arg.Any<CustomerUpdateOptions>());
    }

    [Theory, BitAutoData]
    public async Task UpdateOrganizationNameAndEmail_WhenGatewayCustomerIdIsEmpty_LogsWarningAndReturns(
        Organization organization,
        SutProvider<OrganizationBillingService> sutProvider)
    {
        // Arrange
        organization.GatewayCustomerId = "";
        organization.Name = "Test Organization";
        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();

        // Act
        await sutProvider.Sut.UpdateOrganizationNameAndEmail(organization);

        // Assert
        await stripeAdapter.DidNotReceive().UpdateCustomerAsync(
            Arg.Any<string>(),
            Arg.Any<CustomerUpdateOptions>());
    }

    [Theory, BitAutoData]
    public async Task UpdateOrganizationNameAndEmail_WhenNameIsNull_LogsWarningAndReturns(
        Organization organization,
        SutProvider<OrganizationBillingService> sutProvider)
    {
        // Arrange
        organization.Name = null;
        organization.GatewayCustomerId = "cus_test123";
        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();

        // Act
        await sutProvider.Sut.UpdateOrganizationNameAndEmail(organization);

        // Assert
        await stripeAdapter.DidNotReceive().UpdateCustomerAsync(
            Arg.Any<string>(),
            Arg.Any<CustomerUpdateOptions>());
    }

    [Theory, BitAutoData]
    public async Task UpdateOrganizationNameAndEmail_WhenNameIsEmpty_LogsWarningAndReturns(
        Organization organization,
        SutProvider<OrganizationBillingService> sutProvider)
    {
        // Arrange
        organization.Name = "";
        organization.GatewayCustomerId = "cus_test123";
        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();

        // Act
        await sutProvider.Sut.UpdateOrganizationNameAndEmail(organization);

        // Assert
        await stripeAdapter.DidNotReceive().UpdateCustomerAsync(
            Arg.Any<string>(),
            Arg.Any<CustomerUpdateOptions>());
    }

    [Theory, BitAutoData]
    public async Task UpdateOrganizationNameAndEmail_WhenBillingEmailIsNull_UpdatesWithNull(
        Organization organization,
        SutProvider<OrganizationBillingService> sutProvider)
    {
        // Arrange
        organization.Name = "Test Organization";
        organization.BillingEmail = null;
        organization.GatewayCustomerId = "cus_test123";
        var stripeAdapter = sutProvider.GetDependency<IStripeAdapter>();

        // Act
        await sutProvider.Sut.UpdateOrganizationNameAndEmail(organization);

        // Assert
        await stripeAdapter.Received(1).UpdateCustomerAsync(
            organization.GatewayCustomerId,
            Arg.Is<CustomerUpdateOptions>(options =>
                options.Email == null &&
                options.Description == organization.Name));
    }

    [Theory, BitAutoData]
    public async Task Finalize_ExistingMismatchedTaxExempt_DoesNotReconcile(
        Organization organization,
        SutProvider<OrganizationBillingService> sutProvider)
    {
        organization.PlanType = PlanType.TeamsAnnually;
        organization.GatewayCustomerId = "cus_test123";
        organization.GatewaySubscriptionId = null;

        var plan = MockPlans.Get(PlanType.TeamsAnnually);
        sutProvider.GetDependency<IPricingClient>().GetPlanOrThrow(PlanType.TeamsAnnually).Returns(plan);

        var customer = new Customer
        {
            Id = "cus_test123",
            Tax = new CustomerTax { AutomaticTax = StripeConstants.AutomaticTaxStatus.Supported },
            Address = new Address { Country = "DE" },
            TaxExempt = StripeConstants.TaxExempt.None
        };

        sutProvider.GetDependency<ISubscriberService>()
            .GetCustomerOrThrow(organization, Arg.Any<CustomerGetOptions>())
            .Returns(customer);

        sutProvider.GetDependency<IStripeAdapter>()
            .CreateSubscriptionAsync(Arg.Any<SubscriptionCreateOptions>())
            .Returns(new Subscription { Id = "sub_test123", Status = StripeConstants.SubscriptionStatus.Active });

        sutProvider.GetDependency<IOrganizationRepository>().ReplaceAsync(organization).Returns(Task.CompletedTask);

        var sale = new OrganizationSale
        {
            Organization = organization,
            SubscriptionSetup = new SubscriptionSetup
            {
                PlanType = PlanType.TeamsAnnually,
                PasswordManagerOptions = new SubscriptionSetup.PasswordManager { Seats = 5 }
            }
        };

        await sutProvider.Sut.Finalize(sale);

        await sutProvider.GetDependency<IStripeAdapter>()
            .DidNotReceive()
            .UpdateCustomerAsync(Arg.Any<string>(), Arg.Is<CustomerUpdateOptions>(o => o.TaxExempt != null));
    }

    [Theory, BitAutoData]
    public async Task UpdateSubscriptionPlanFrequency_Blocked_ThrowsAndDoesNotUpdate(
        Organization organization,
        SutProvider<OrganizationBillingService> sutProvider)
    {
        ArrangePlanFrequencyChange(organization, sutProvider, selfServeBlocked: true);

        var exception = await Assert.ThrowsAsync<BadRequestException>(() =>
            sutProvider.Sut.UpdateSubscriptionPlanFrequency(organization, PlanType.TeamsAnnually));

        Assert.Equal(SubscriptionChangesBlockedErrors.Message, exception.Message);
        await sutProvider.GetDependency<IStripeAdapter>().DidNotReceiveWithAnyArgs()
            .UpdateSubscriptionAsync(default!, default!);
        await sutProvider.GetDependency<IOrganizationRepository>().DidNotReceiveWithAnyArgs()
            .ReplaceAsync(default!);
    }

    [Theory, BitAutoData]
    public async Task UpdateSubscriptionPlanFrequency_FetchesWithScheduleExpanded(
        Organization organization,
        SutProvider<OrganizationBillingService> sutProvider)
    {
        ArrangePlanFrequencyChange(organization, sutProvider, selfServeBlocked: false);

        await sutProvider.Sut.UpdateSubscriptionPlanFrequency(organization, PlanType.TeamsAnnually);

        await sutProvider.GetDependency<ISubscriberService>().Received(1)
            .GetSubscriptionOrThrow(organization, Arg.Is<SubscriptionGetOptions>(o => o.Expand.Contains("schedule")));
    }

    private static void ArrangePlanFrequencyChange(
        Organization organization,
        SutProvider<OrganizationBillingService> sutProvider,
        bool selfServeBlocked)
    {
        organization.PlanType = PlanType.TeamsMonthly;

        var subscription = new Subscription
        {
            Id = "sub_test123",
            Items = new StripeList<SubscriptionItem>
            {
                Data = [new SubscriptionItem { Id = "si_test123", Quantity = 5, Price = new Price { Id = "price_test123" } }]
            }
        };

        sutProvider.GetDependency<ISubscriberService>()
            .GetSubscriptionOrThrow(organization, Arg.Any<SubscriptionGetOptions>())
            .Returns(subscription);
        sutProvider.GetDependency<ISubscriptionChangesBlockedQuery>().Run(Arg.Any<Organization>(), subscription).Returns(selfServeBlocked);
        sutProvider.GetDependency<IPricingClient>().GetPlanOrThrow(PlanType.TeamsMonthly)
            .Returns(MockPlans.Get(PlanType.TeamsMonthly));
        sutProvider.GetDependency<IPricingClient>().GetPlanOrThrow(PlanType.TeamsAnnually)
            .Returns(MockPlans.Get(PlanType.TeamsAnnually));
    }
}
