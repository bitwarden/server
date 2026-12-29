using Bit.Core.AdminConsole.AbilitiesCache;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.Billing.Commands;
using Bit.Core.Billing.Constants;
using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Payment.Models;
using Bit.Core.Billing.Payment.Queries;
using Bit.Core.Billing.Premium.Commands;
using Bit.Core.Billing.Pricing;
using Bit.Core.Billing.Services;
using Bit.Core.Billing.Subscriptions.Models;
using Bit.Core.Billing.Tax.Services;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.Models.Data;
using Bit.Core.Platform.Push;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Test.Common.AutoFixture.Attributes;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Stripe;
using Xunit;
using PremiumPlan = Bit.Core.Billing.Pricing.Premium.Plan;
using PremiumPurchasable = Bit.Core.Billing.Pricing.Premium.Purchasable;

namespace Bit.Core.Test.Billing.Premium.Commands;

public class UpgradePremiumToOrganizationCommandTests
{
    private const string PayPalDeclinedMessage =
        "We couldn't process your PayPal payment, so your upgrade wasn't completed. Please try again or use a different payment method.";

    // Concrete test implementation of the abstract Plan record
    private record TestPlan : Core.Models.StaticStore.Plan
    {
        public TestPlan(
            PlanType planType,
            string? stripePlanId = null,
            string? stripeSeatPlanId = null,
            string? stripePremiumAccessPlanId = null,
            string? stripeStoragePlanId = null,
            int baseSeats = 1,
            bool hasRiskInsights = false)
        {
            Type = planType;
            ProductTier = ProductTierType.Teams;
            Name = "Test Plan";
            IsAnnual = true;
            NameLocalizationKey = "";
            DescriptionLocalizationKey = "";
            CanBeUsedByBusiness = true;
            HasSelfHost = false;
            HasPolicies = false;
            HasGroups = false;
            HasDirectory = false;
            HasEvents = false;
            HasTotp = false;
            Has2fa = false;
            HasApi = false;
            HasSso = false;
            HasOrganizationDomains = false;
            HasKeyConnector = false;
            HasScim = false;
            HasRiskInsights = hasRiskInsights;
            HasResetPassword = false;
            UsersGetPremium = false;
            HasCustomPermissions = false;
            UpgradeSortOrder = 0;
            DisplaySortOrder = 0;
            LegacyYear = null;
            Disabled = false;
            PasswordManager = new PasswordManagerPlanFeatures
            {
                StripePlanId = stripePlanId,
                StripeSeatPlanId = stripeSeatPlanId,
                StripePremiumAccessPlanId = stripePremiumAccessPlanId,
                StripeStoragePlanId = stripeStoragePlanId,
                BasePrice = 0,
                SeatPrice = 0,
                ProviderPortalSeatPrice = 0,
                AllowSeatAutoscale = true,
                HasAdditionalSeatsOption = true,
                BaseSeats = baseSeats,
                HasPremiumAccessOption = !string.IsNullOrEmpty(stripePremiumAccessPlanId),
                PremiumAccessOptionPrice = 0,
                MaxSeats = null,
                BaseStorageGb = 1,
                HasAdditionalStorageOption = !string.IsNullOrEmpty(stripeStoragePlanId),
                AdditionalStoragePricePerGb = 0,
                MaxCollections = null
            };
            SecretsManager = null;
        }
    }

    private static Core.Models.StaticStore.Plan CreateTestPlan(
        PlanType planType,
        string? stripePlanId = null,
        string? stripeSeatPlanId = null,
        string? stripePremiumAccessPlanId = null,
        string? stripeStoragePlanId = null,
        int baseSeats = 1,
        bool hasRiskInsights = false) =>
        new TestPlan(planType, stripePlanId, stripeSeatPlanId, stripePremiumAccessPlanId, stripeStoragePlanId, baseSeats, hasRiskInsights);

    private static PremiumPlan CreateTestPremiumPlan(
        string seatPriceId = "premium-annually",
        string storagePriceId = "personal-storage-gb-annually",
        bool available = true)
    {
        return new PremiumPlan
        {
            Name = "Premium",
            LegacyYear = null,
            Available = available,
            Seat = new PremiumPurchasable
            {
                StripePriceId = seatPriceId,
                Price = 10m,
                Provided = 1
            },
            Storage = new PremiumPurchasable
            {
                StripePriceId = storagePriceId,
                Price = 4m,
                Provided = 1
            }
        };
    }

    private static List<PremiumPlan> CreateTestPremiumPlansList()
    {
        return
        [
            CreateTestPremiumPlan(available: true),
            // Legacy plan from 2020
            CreateTestPremiumPlan("premium-annually-2020", "personal-storage-gb-annually-2020", available: false)
        ];
    }


    private readonly IPricingClient _pricingClient = Substitute.For<IPricingClient>();
    private readonly IStripeAdapter _stripeAdapter = Substitute.For<IStripeAdapter>();
    private readonly IPriceIncreaseScheduler _priceIncreaseScheduler = Substitute.For<IPriceIncreaseScheduler>();
    private readonly IUserService _userService = Substitute.For<IUserService>();
    private readonly IOrganizationRepository _organizationRepository = Substitute.For<IOrganizationRepository>();
    private readonly IOrganizationUserRepository _organizationUserRepository = Substitute.For<IOrganizationUserRepository>();
    private readonly IOrganizationApiKeyRepository _organizationApiKeyRepository = Substitute.For<IOrganizationApiKeyRepository>();
    private readonly ICollectionRepository _collectionRepository = Substitute.For<ICollectionRepository>();
    private readonly IOrganizationAbilityCacheService _organizationAbilityCacheService = Substitute.For<IOrganizationAbilityCacheService>();
    private readonly IBraintreeService _braintreeService = Substitute.For<IBraintreeService>();
    private readonly IGetPaymentMethodQuery _getPaymentMethodQuery = Substitute.For<IGetPaymentMethodQuery>();
    private readonly IPushNotificationService _pushNotificationService = Substitute.For<IPushNotificationService>();
    private readonly ILogger<UpgradePremiumToOrganizationCommand> _logger = Substitute.For<ILogger<UpgradePremiumToOrganizationCommand>>();
    private readonly ITaxService _taxService = Substitute.For<ITaxService>();
    private readonly UpgradePremiumToOrganizationCommand _command;

    public UpgradePremiumToOrganizationCommandTests()
    {
        // Default: card customer with a default payment method and a payment method present
        _stripeAdapter.UpdateCustomerAsync(Arg.Any<string>(), Arg.Any<CustomerUpdateOptions>())
            .Returns(Task.FromResult(new Customer
            {
                Metadata = new Dictionary<string, string>(),
                InvoiceSettings = new CustomerInvoiceSettings { DefaultPaymentMethodId = "pm_card_123" }
            }));
        _getPaymentMethodQuery.Run(Arg.Any<User>()).Returns(new MaskedPaymentMethod(new MaskedCard
        {
            Brand = "visa",
            Last4 = "4242",
            Expiration = "12/25"
        }));

        _command = new UpgradePremiumToOrganizationCommand(
            _logger,
            _pricingClient,
            _stripeAdapter,
            _priceIncreaseScheduler,
            _userService,
            _organizationRepository,
            _organizationUserRepository,
            _organizationApiKeyRepository,
            _collectionRepository,
            _braintreeService,
            _getPaymentMethodQuery,
            _organizationAbilityCacheService,
            _pushNotificationService,
            _taxService);
    }

    private static Core.Billing.Payment.Models.BillingAddress CreateTestBillingAddress() =>
        new() { Country = "US", PostalCode = "12345" };

    [Theory, BitAutoData]
    public async Task Run_UserNotPremium_ReturnsBadRequest(User user)
    {
        // Arrange
        user.Premium = false;

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", null, PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.IsT1);
        var badRequest = result.AsT1;
        Assert.Equal("User does not have an active Premium subscription.", badRequest.Response);
    }

    [Theory, BitAutoData]
    public async Task Run_UserNoGatewaySubscriptionId_ReturnsBadRequest(User user)
    {
        // Arrange
        user.Premium = true;
        user.GatewaySubscriptionId = null;

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", null, PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.IsT1);
        var badRequest = result.AsT1;
        Assert.Equal("User does not have an active Premium subscription.", badRequest.Response);
    }

    [Theory, BitAutoData]
    public async Task Run_UserEmptyGatewaySubscriptionId_ReturnsBadRequest(User user)
    {
        // Arrange
        user.Premium = true;
        user.GatewaySubscriptionId = "";

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", null, PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.IsT1);
        var badRequest = result.AsT1;
        Assert.Equal("User does not have an active Premium subscription.", badRequest.Response);
    }

    [Theory, BitAutoData]
    public async Task Run_SuccessfulUpgrade_SeatBasedPlan_ReturnsSuccess(User user)
    {
        // Arrange
        user.Premium = true;
        user.GatewaySubscriptionId = "sub_123";
        user.GatewayCustomerId = "cus_123";
        user.Id = Guid.NewGuid();

        var currentPeriodEnd = DateTime.UtcNow.AddMonths(1);
        var mockSubscription = new Subscription
        {
            Id = "sub_123",
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem()
                    {
                        Id = "si_premium",
                        Price = new Price { Id = "premium-annually" },
                        CurrentPeriodEnd = currentPeriodEnd
                    }
                ]
            },
            Metadata = new Dictionary<string, string>()
        };

        var mockPremiumPlans = CreateTestPremiumPlansList();
        var mockPlan = CreateTestPlan(
            PlanType.TeamsAnnually,
            stripeSeatPlanId: "teams-seat-annually"
        );

        _stripeAdapter.GetSubscriptionAsync("sub_123")
            .Returns(mockSubscription);
        _pricingClient.ListPremiumPlans().Returns(mockPremiumPlans);
        _pricingClient.GetPlanOrThrow(PlanType.TeamsAnnually).Returns(mockPlan);
        _stripeAdapter.UpdateCustomerAsync(Arg.Any<string>(), Arg.Any<CustomerUpdateOptions>()).Returns(Task.FromResult(new Customer()));
        _stripeAdapter.UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>())
            .Returns(Task.FromResult(mockSubscription));
        _organizationRepository.CreateAsync(Arg.Any<Organization>()).Returns(callInfo => Task.FromResult(callInfo.Arg<Organization>()));
        _organizationApiKeyRepository.CreateAsync(Arg.Any<OrganizationApiKey>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationApiKey>()));
        _organizationUserRepository.CreateAsync(Arg.Any<OrganizationUser>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationUser>()));
        _organizationAbilityCacheService.UpsertOrganizationAbilityAsync(Arg.Any<Organization>()).Returns(Task.CompletedTask);
        _userService.SaveUserAsync(user).Returns(Task.CompletedTask);

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", null, PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.Success);
        var organizationId = result.AsT0;
        Assert.NotEqual(Guid.Empty, organizationId);

        await _stripeAdapter.Received(1).UpdateSubscriptionAsync(
            "sub_123",
            Arg.Is<SubscriptionUpdateOptions>(opts =>
                opts.Items.Count == 1 && // Only 1 item: modify existing password manager item (no storage to delete)
                opts.Items.Any(i => i.Id == "si_premium" && i.Price == "teams-seat-annually" && i.Quantity == 1 && i.Deleted != true)));

        await _organizationRepository.Received(1).CreateAsync(Arg.Is<Organization>(o =>
            o.Name == "My Organization" &&
            o.Gateway == GatewayType.Stripe &&
            o.GatewaySubscriptionId == "sub_123" &&
            o.GatewayCustomerId == "cus_123"));
        await _organizationUserRepository.Received(1).CreateAsync(Arg.Is<OrganizationUser>(ou =>
            ou.Key == "encrypted-key" &&
            ou.Status == OrganizationUserStatusType.Confirmed));
        await _organizationApiKeyRepository.Received(1).CreateAsync(Arg.Any<OrganizationApiKey>());

        await _userService.Received(1).SaveUserAsync(Arg.Is<User>(u =>
            u.Premium == false &&
            u.GatewaySubscriptionId == null &&
            u.GatewayCustomerId == null));

    }

    [Theory, BitAutoData]
    public async Task Run_SuccessfulUpgrade_NonSeatBasedPlan_ReturnsSuccess(User user)
    {
        // Arrange
        user.Premium = true;
        user.GatewaySubscriptionId = "sub_123";
        user.GatewayCustomerId = "cus_123";

        var currentPeriodEnd = DateTime.UtcNow.AddMonths(1);
        var mockSubscription = new Subscription
        {
            Id = "sub_123",
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem()
                    {
                        Id = "si_premium",
                        Price = new Price { Id = "premium-annually" },
                        CurrentPeriodEnd = currentPeriodEnd
                    }
                ]
            },
            Metadata = new Dictionary<string, string>()
        };

        var mockPremiumPlans = CreateTestPremiumPlansList();
        var mockPlan = CreateTestPlan(
            PlanType.FamiliesAnnually,
            stripePlanId: "families-plan-annually",
            stripeSeatPlanId: null, // Non-seat-based
            baseSeats: 6
        );

        _stripeAdapter.GetSubscriptionAsync("sub_123")
            .Returns(mockSubscription);
        _pricingClient.ListPremiumPlans().Returns(mockPremiumPlans);
        _pricingClient.GetPlanOrThrow(PlanType.FamiliesAnnually).Returns(mockPlan);
        _stripeAdapter.UpdateCustomerAsync(Arg.Any<string>(), Arg.Any<CustomerUpdateOptions>()).Returns(Task.FromResult(new Customer()));
        _stripeAdapter.UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>())
            .Returns(Task.FromResult(mockSubscription));
        _organizationRepository.CreateAsync(Arg.Any<Organization>()).Returns(callInfo => Task.FromResult(callInfo.Arg<Organization>()));
        _organizationApiKeyRepository.CreateAsync(Arg.Any<OrganizationApiKey>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationApiKey>()));
        _organizationUserRepository.CreateAsync(Arg.Any<OrganizationUser>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationUser>()));
        _organizationAbilityCacheService.UpsertOrganizationAbilityAsync(Arg.Any<Organization>()).Returns(Task.CompletedTask);
        _userService.SaveUserAsync(user).Returns(Task.CompletedTask);

        // Act
        var result = await _command.Run(user, "My Families Org", "encrypted-key", "public-key", "encrypted-private-key", null, PlanType.FamiliesAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.Success);
        var organizationId = result.AsT0;
        Assert.NotEqual(Guid.Empty, organizationId);

        await _stripeAdapter.Received(1).UpdateSubscriptionAsync(
            "sub_123",
            Arg.Is<SubscriptionUpdateOptions>(opts =>
                opts.Items.Count == 1 && // Only 1 item: modify existing password manager item (no storage to delete)
                opts.Items.Any(i => i.Id == "si_premium" && i.Price == "families-plan-annually" && i.Quantity == 1 && i.Deleted != true)));

        await _organizationRepository.Received(1).CreateAsync(Arg.Is<Organization>(o =>
            o.Name == "My Families Org" &&
            o.Seats == 6));
        await _userService.Received(1).SaveUserAsync(Arg.Is<User>(u =>
            u.Premium == false &&
            u.GatewaySubscriptionId == null));
    }


    [Theory, BitAutoData]
    public async Task Run_AddsMetadataWithOriginalPremiumPriceId(User user)
    {
        // Arrange
        user.Premium = true;
        user.GatewaySubscriptionId = "sub_123";

        var mockSubscription = new Subscription
        {
            Id = "sub_123",
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem()
                    {
                        Id = "si_premium",
                        Price = new Price { Id = "premium-annually" },
                        CurrentPeriodEnd = DateTime.UtcNow.AddMonths(1)
                    }
                ]
            },
            Metadata = new Dictionary<string, string>
            {
                ["userId"] = user.Id.ToString()
            }
        };

        var mockPremiumPlans = CreateTestPremiumPlansList();
        var mockPlan = CreateTestPlan(
            PlanType.TeamsAnnually,
            stripeSeatPlanId: "teams-seat-annually"
        );

        _stripeAdapter.GetSubscriptionAsync("sub_123")
            .Returns(mockSubscription);
        _pricingClient.ListPremiumPlans().Returns(mockPremiumPlans);
        _pricingClient.GetPlanOrThrow(PlanType.TeamsAnnually).Returns(mockPlan);
        _stripeAdapter.UpdateCustomerAsync(Arg.Any<string>(), Arg.Any<CustomerUpdateOptions>()).Returns(Task.FromResult(new Customer()));
        _stripeAdapter.UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>())
            .Returns(Task.FromResult(mockSubscription));
        _userService.SaveUserAsync(user).Returns(Task.CompletedTask);

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", null, PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.Success);
        var organizationId = result.AsT0;
        Assert.NotEqual(Guid.Empty, organizationId);

        await _stripeAdapter.Received(1).UpdateSubscriptionAsync(
            "sub_123",
            Arg.Is<SubscriptionUpdateOptions>(opts =>
                opts.Metadata.ContainsKey(StripeConstants.MetadataKeys.OrganizationId) &&
                opts.Metadata.ContainsKey(StripeConstants.MetadataKeys.UserId) &&
                opts.Metadata[StripeConstants.MetadataKeys.UserId] == string.Empty)); // Removes userId to unlink from User
    }

    [Theory, BitAutoData]
    public async Task Run_UserOnLegacyPremiumPlan_SuccessfullyDeletesLegacyItems(User user)
    {
        // Arrange
        user.Premium = true;
        user.GatewaySubscriptionId = "sub_123";
        user.GatewayCustomerId = "cus_123";

        var currentPeriodEnd = DateTime.UtcNow.AddMonths(1);
        var mockSubscription = new Subscription
        {
            Id = "sub_123",
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem()
                    {
                        Id = "si_premium_legacy",
                        Price = new Price { Id = "premium-annually-2020" }, // Legacy price ID
                        CurrentPeriodEnd = currentPeriodEnd
                    },

                    new SubscriptionItem()
                    {
                        Id = "si_storage_legacy",
                        Price = new Price { Id = "personal-storage-gb-annually-2020" }, // Legacy storage price ID
                        CurrentPeriodEnd = currentPeriodEnd
                    }
                ]
            },
            Metadata = new Dictionary<string, string>()
        };

        var mockPremiumPlans = CreateTestPremiumPlansList();
        var mockPlan = CreateTestPlan(
            PlanType.TeamsAnnually,
            stripeSeatPlanId: "teams-seat-annually"
        );

        _stripeAdapter.GetSubscriptionAsync("sub_123")
            .Returns(mockSubscription);
        _pricingClient.ListPremiumPlans().Returns(mockPremiumPlans);
        _pricingClient.GetPlanOrThrow(PlanType.TeamsAnnually).Returns(mockPlan);
        _stripeAdapter.UpdateCustomerAsync(Arg.Any<string>(), Arg.Any<CustomerUpdateOptions>()).Returns(Task.FromResult(new Customer()));
        _stripeAdapter.UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>())
            .Returns(Task.FromResult(mockSubscription));
        _organizationRepository.CreateAsync(Arg.Any<Organization>()).Returns(callInfo => Task.FromResult(callInfo.Arg<Organization>()));
        _organizationApiKeyRepository.CreateAsync(Arg.Any<OrganizationApiKey>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationApiKey>()));
        _organizationUserRepository.CreateAsync(Arg.Any<OrganizationUser>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationUser>()));
        _organizationAbilityCacheService.UpsertOrganizationAbilityAsync(Arg.Any<Organization>()).Returns(Task.CompletedTask);
        _userService.SaveUserAsync(user).Returns(Task.CompletedTask);

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", null, PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.Success);
        var organizationId = result.AsT0;
        Assert.NotEqual(Guid.Empty, organizationId);

        // Verify that legacy password manager item is modified and legacy storage is deleted
        await _stripeAdapter.Received(1).UpdateSubscriptionAsync(
            "sub_123",
            Arg.Is<SubscriptionUpdateOptions>(opts =>
                opts.Items.Count == 2 && // 1 modified (legacy PM to new price) + 1 deleted (legacy storage)
                opts.Items.Count(i => i.Id == "si_premium_legacy" && i.Price == "teams-seat-annually" && i.Quantity == 1 && i.Deleted != true) == 1 && // Legacy PM modified
                opts.Items.Count(i => i.Deleted == true && i.Id == "si_storage_legacy") == 1)); // Legacy storage deleted
    }

    [Theory, BitAutoData]
    public async Task Run_UserHasPremiumPlusOtherProducts_OnlyDeletesPremiumItems(User user)
    {
        // Arrange
        user.Premium = true;
        user.GatewaySubscriptionId = "sub_123";
        user.GatewayCustomerId = "cus_123";

        var currentPeriodEnd = DateTime.UtcNow.AddMonths(1);
        var mockSubscription = new Subscription
        {
            Id = "sub_123",
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem()
                    {
                        Id = "si_premium",
                        Price = new Price { Id = "premium-annually" },
                        CurrentPeriodEnd = currentPeriodEnd
                    },

                    new SubscriptionItem
                    {
                        Id = "si_other_product",
                        Price = new Price { Id = "some-other-product-id" }, // Non-premium item
                        CurrentPeriodEnd = currentPeriodEnd
                    }
                ]
            },
            Metadata = new Dictionary<string, string>()
        };

        var mockPremiumPlans = CreateTestPremiumPlansList();
        var mockPlan = CreateTestPlan(
            PlanType.TeamsAnnually,
            stripeSeatPlanId: "teams-seat-annually"
        );

        _stripeAdapter.GetSubscriptionAsync("sub_123")
            .Returns(mockSubscription);
        _pricingClient.ListPremiumPlans().Returns(mockPremiumPlans);
        _pricingClient.GetPlanOrThrow(PlanType.TeamsAnnually).Returns(mockPlan);
        _stripeAdapter.UpdateCustomerAsync(Arg.Any<string>(), Arg.Any<CustomerUpdateOptions>()).Returns(Task.FromResult(new Customer()));
        _stripeAdapter.UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>())
            .Returns(Task.FromResult(mockSubscription));
        _organizationRepository.CreateAsync(Arg.Any<Organization>()).Returns(callInfo => Task.FromResult(callInfo.Arg<Organization>()));
        _organizationApiKeyRepository.CreateAsync(Arg.Any<OrganizationApiKey>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationApiKey>()));
        _organizationUserRepository.CreateAsync(Arg.Any<OrganizationUser>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationUser>()));
        _organizationAbilityCacheService.UpsertOrganizationAbilityAsync(Arg.Any<Organization>()).Returns(Task.CompletedTask);
        _userService.SaveUserAsync(user).Returns(Task.CompletedTask);

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", null, PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.Success);
        var organizationId = result.AsT0;
        Assert.NotEqual(Guid.Empty, organizationId);

        // Verify that ONLY the premium password manager item is modified (not other products)
        // Note: We modify the specific premium item by ID, so other products are untouched
        await _stripeAdapter.Received(1).UpdateSubscriptionAsync(
            "sub_123",
            Arg.Is<SubscriptionUpdateOptions>(opts =>
                opts.Items.Count == 1 && // Only modify premium password manager item
                opts.Items.Count(i => i.Id == "si_premium" && i.Price == "teams-seat-annually" && i.Quantity == 1 && i.Deleted != true) == 1 && // Premium item modified
                opts.Items.Count(i => i.Id == "si_other_product") == 0)); // Other product NOT in update (untouched)
    }

    [Theory, BitAutoData]
    public async Task Run_NoPremiumSubscriptionItemFound_ReturnsBadRequest(User user)
    {
        // Arrange
        user.Premium = true;
        user.GatewaySubscriptionId = "sub_123";

        var mockSubscription = new Subscription
        {
            Id = "sub_123",
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem()
                    {
                        Id = "si_other",
                        Price = new Price { Id = "some-other-product" }, // Not a premium plan
                        CurrentPeriodEnd = DateTime.UtcNow.AddMonths(1)
                    }
                ]
            },
            Metadata = new Dictionary<string, string>()
        };

        var mockPremiumPlans = CreateTestPremiumPlansList();

        _stripeAdapter.GetSubscriptionAsync("sub_123")
            .Returns(mockSubscription);
        _pricingClient.ListPremiumPlans().Returns(mockPremiumPlans);

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", null, PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.IsT1);
        var badRequest = result.AsT1;
        Assert.Equal("Premium subscription password manager item not found.", badRequest.Response);
    }

    [Theory, BitAutoData]
    public async Task Run_UpdatesCustomerBillingAddress(User user)
    {
        // Arrange
        user.Premium = true;
        user.GatewaySubscriptionId = "sub_123";
        user.GatewayCustomerId = "cus_123";

        var mockSubscription = new Subscription
        {
            Id = "sub_123",
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem { Id = "si_premium", Price = new Price { Id = "premium-annually" } }
                ]
            },
            Metadata = new Dictionary<string, string>()
        };

        var mockPremiumPlans = CreateTestPremiumPlansList();
        var mockPlan = CreateTestPlan(PlanType.TeamsAnnually, stripeSeatPlanId: "teams-seat-annually");

        _stripeAdapter.GetSubscriptionAsync("sub_123").Returns(mockSubscription);
        _pricingClient.ListPremiumPlans().Returns(mockPremiumPlans);
        _pricingClient.GetPlanOrThrow(PlanType.TeamsAnnually).Returns(mockPlan);
        _stripeAdapter.UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>()).Returns(mockSubscription);
        _stripeAdapter.UpdateCustomerAsync(Arg.Any<string>(), Arg.Any<CustomerUpdateOptions>()).Returns(Task.FromResult(new Customer()));
        _organizationRepository.CreateAsync(Arg.Any<Organization>()).Returns(callInfo => Task.FromResult(callInfo.Arg<Organization>()));
        _organizationApiKeyRepository.CreateAsync(Arg.Any<OrganizationApiKey>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationApiKey>()));
        _organizationUserRepository.CreateAsync(Arg.Any<OrganizationUser>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationUser>()));
        _organizationAbilityCacheService.UpsertOrganizationAbilityAsync(Arg.Any<Organization>()).Returns(Task.CompletedTask);
        _userService.SaveUserAsync(user).Returns(Task.CompletedTask);

        var billingAddress = new Core.Billing.Payment.Models.BillingAddress { Country = "US", PostalCode = "12345" };

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", null, PlanType.TeamsAnnually, billingAddress);

        // Assert
        Assert.True(result.Success);
        var organizationId = result.AsT0;
        Assert.NotEqual(Guid.Empty, organizationId);

        await _stripeAdapter.Received(1).UpdateCustomerAsync(
            "cus_123",
            Arg.Is<CustomerUpdateOptions>(opts =>
                opts.Address.Country == "US" &&
                opts.Address.PostalCode == "12345"));
    }

    [Theory, BitAutoData]
    public async Task Run_EnablesAutomaticTaxOnSubscription(User user)
    {
        // Arrange
        user.Premium = true;
        user.GatewaySubscriptionId = "sub_123";
        user.GatewayCustomerId = "cus_123";

        var mockSubscription = new Subscription
        {
            Id = "sub_123",
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem { Id = "si_premium", Price = new Price { Id = "premium-annually" } }
                ]
            },
            Metadata = new Dictionary<string, string>()
        };

        var mockPremiumPlans = CreateTestPremiumPlansList();
        var mockPlan = CreateTestPlan(PlanType.TeamsAnnually, stripeSeatPlanId: "teams-seat-annually");

        _stripeAdapter.GetSubscriptionAsync("sub_123").Returns(mockSubscription);
        _pricingClient.ListPremiumPlans().Returns(mockPremiumPlans);
        _pricingClient.GetPlanOrThrow(PlanType.TeamsAnnually).Returns(mockPlan);
        _stripeAdapter.UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>()).Returns(mockSubscription);
        _stripeAdapter.UpdateCustomerAsync(Arg.Any<string>(), Arg.Any<CustomerUpdateOptions>()).Returns(Task.FromResult(new Customer()));
        _organizationRepository.CreateAsync(Arg.Any<Organization>()).Returns(callInfo => Task.FromResult(callInfo.Arg<Organization>()));
        _organizationApiKeyRepository.CreateAsync(Arg.Any<OrganizationApiKey>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationApiKey>()));
        _organizationUserRepository.CreateAsync(Arg.Any<OrganizationUser>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationUser>()));
        _organizationAbilityCacheService.UpsertOrganizationAbilityAsync(Arg.Any<Organization>()).Returns(Task.CompletedTask);
        _userService.SaveUserAsync(user).Returns(Task.CompletedTask);

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", null, PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.Success);
        var organizationId = result.AsT0;
        Assert.NotEqual(Guid.Empty, organizationId);

        await _stripeAdapter.Received(1).UpdateSubscriptionAsync(
            "sub_123",
            Arg.Is<SubscriptionUpdateOptions>(opts =>
                opts.AutomaticTax != null &&
                opts.AutomaticTax.Enabled == true));
    }

    [Theory, BitAutoData]
    public async Task Run_UsesAlwaysInvoiceProrationBehavior(User user)
    {
        // Arrange
        user.Premium = true;
        user.GatewaySubscriptionId = "sub_123";
        user.GatewayCustomerId = "cus_123";

        var mockSubscription = new Subscription
        {
            Id = "sub_123",
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem { Id = "si_premium", Price = new Price { Id = "premium-annually" } }
                ]
            },
            Metadata = new Dictionary<string, string>()
        };

        var mockPremiumPlans = CreateTestPremiumPlansList();
        var mockPlan = CreateTestPlan(PlanType.TeamsAnnually, stripeSeatPlanId: "teams-seat-annually");

        _stripeAdapter.GetSubscriptionAsync("sub_123").Returns(mockSubscription);
        _pricingClient.ListPremiumPlans().Returns(mockPremiumPlans);
        _pricingClient.GetPlanOrThrow(PlanType.TeamsAnnually).Returns(mockPlan);
        _stripeAdapter.UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>()).Returns(mockSubscription);
        _stripeAdapter.UpdateCustomerAsync(Arg.Any<string>(), Arg.Any<CustomerUpdateOptions>()).Returns(Task.FromResult(new Customer()));
        _organizationRepository.CreateAsync(Arg.Any<Organization>()).Returns(callInfo => Task.FromResult(callInfo.Arg<Organization>()));
        _organizationApiKeyRepository.CreateAsync(Arg.Any<OrganizationApiKey>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationApiKey>()));
        _organizationUserRepository.CreateAsync(Arg.Any<OrganizationUser>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationUser>()));
        _organizationAbilityCacheService.UpsertOrganizationAbilityAsync(Arg.Any<Organization>()).Returns(Task.CompletedTask);
        _userService.SaveUserAsync(user).Returns(Task.CompletedTask);

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", null, PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.Success);
        var organizationId = result.AsT0;
        Assert.NotEqual(Guid.Empty, organizationId);

        await _stripeAdapter.Received(1).UpdateSubscriptionAsync(
            "sub_123",
            Arg.Is<SubscriptionUpdateOptions>(opts =>
                opts.ProrationBehavior == "always_invoice"));
    }

    [Theory, BitAutoData]
    public async Task Run_ModifiesExistingSubscriptionItem_NotDeleteAndRecreate(User user)
    {
        // Arrange
        user.Premium = true;
        user.GatewaySubscriptionId = "sub_123";
        user.GatewayCustomerId = "cus_123";

        var mockSubscription = new Subscription
        {
            Id = "sub_123",
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem { Id = "si_premium", Price = new Price { Id = "premium-annually" } }
                ]
            },
            Metadata = new Dictionary<string, string>()
        };

        var mockPremiumPlans = CreateTestPremiumPlansList();
        var mockPlan = CreateTestPlan(PlanType.TeamsAnnually, stripeSeatPlanId: "teams-seat-annually");

        _stripeAdapter.GetSubscriptionAsync("sub_123").Returns(mockSubscription);
        _pricingClient.ListPremiumPlans().Returns(mockPremiumPlans);
        _pricingClient.GetPlanOrThrow(PlanType.TeamsAnnually).Returns(mockPlan);
        _stripeAdapter.UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>()).Returns(mockSubscription);
        _stripeAdapter.UpdateCustomerAsync(Arg.Any<string>(), Arg.Any<CustomerUpdateOptions>()).Returns(Task.FromResult(new Customer()));
        _organizationRepository.CreateAsync(Arg.Any<Organization>()).Returns(callInfo => Task.FromResult(callInfo.Arg<Organization>()));
        _organizationApiKeyRepository.CreateAsync(Arg.Any<OrganizationApiKey>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationApiKey>()));
        _organizationUserRepository.CreateAsync(Arg.Any<OrganizationUser>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationUser>()));
        _organizationAbilityCacheService.UpsertOrganizationAbilityAsync(Arg.Any<Organization>()).Returns(Task.CompletedTask);
        _userService.SaveUserAsync(user).Returns(Task.CompletedTask);

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", null, PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.Success);
        var organizationId = result.AsT0;
        Assert.NotEqual(Guid.Empty, organizationId);

        // Verify that the subscription item was modified, not deleted
        await _stripeAdapter.Received(1).UpdateSubscriptionAsync(
            "sub_123",
            Arg.Is<SubscriptionUpdateOptions>(opts =>
                // Should have an item with the original ID being modified
                opts.Items.Any(item =>
                    item.Id == "si_premium" &&
                    item.Price == "teams-seat-annually" &&
                    item.Quantity == 1 &&
                    item.Deleted != true)));
    }

    [Theory, BitAutoData]
    public async Task Run_CreatesOrganizationWithCorrectSettings(User user)
    {
        // Arrange
        user.Premium = true;
        user.GatewaySubscriptionId = "sub_123";
        user.GatewayCustomerId = "cus_123";

        var mockSubscription = new Subscription
        {
            Id = "sub_123",
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem { Id = "si_premium", Price = new Price { Id = "premium-annually" } }
                ]
            },
            Metadata = new Dictionary<string, string>()
        };

        var mockPremiumPlans = CreateTestPremiumPlansList();
        var mockPlan = CreateTestPlan(PlanType.TeamsAnnually, stripeSeatPlanId: "teams-seat-annually", hasRiskInsights: true);

        _stripeAdapter.GetSubscriptionAsync("sub_123").Returns(mockSubscription);
        _pricingClient.ListPremiumPlans().Returns(mockPremiumPlans);
        _pricingClient.GetPlanOrThrow(PlanType.TeamsAnnually).Returns(mockPlan);
        _stripeAdapter.UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>()).Returns(mockSubscription);
        _stripeAdapter.UpdateCustomerAsync(Arg.Any<string>(), Arg.Any<CustomerUpdateOptions>()).Returns(Task.FromResult(new Customer()));
        _organizationRepository.CreateAsync(Arg.Any<Organization>()).Returns(callInfo => Task.FromResult(callInfo.Arg<Organization>()));
        _organizationApiKeyRepository.CreateAsync(Arg.Any<OrganizationApiKey>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationApiKey>()));
        _organizationUserRepository.CreateAsync(Arg.Any<OrganizationUser>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationUser>()));
        _organizationAbilityCacheService.UpsertOrganizationAbilityAsync(Arg.Any<Organization>()).Returns(Task.CompletedTask);
        _userService.SaveUserAsync(user).Returns(Task.CompletedTask);

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", null, PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.Success);
        var organizationId = result.AsT0;
        Assert.NotEqual(Guid.Empty, organizationId);

        await _organizationRepository.Received(1).CreateAsync(
            Arg.Is<Organization>(org =>
                org.Name == "My Organization" &&
                org.BillingEmail == user.Email &&
                org.PlanType == PlanType.TeamsAnnually &&
                org.Seats == 1 &&
                org.Gateway == GatewayType.Stripe &&
                org.GatewayCustomerId == "cus_123" &&
                org.GatewaySubscriptionId == "sub_123" &&
                org.UseRiskInsights == mockPlan.HasRiskInsights &&
                org.Enabled == true));
    }

    [Theory, BitAutoData]
    public async Task Run_CreatesOrganizationApiKeyWithCorrectType(User user)
    {
        // Arrange
        user.Premium = true;
        user.GatewaySubscriptionId = "sub_123";
        user.GatewayCustomerId = "cus_123";

        var mockSubscription = new Subscription
        {
            Id = "sub_123",
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem { Id = "si_premium", Price = new Price { Id = "premium-annually" } }
                ]
            },
            Metadata = new Dictionary<string, string>()
        };

        var mockPremiumPlans = CreateTestPremiumPlansList();
        var mockPlan = CreateTestPlan(PlanType.TeamsAnnually, stripeSeatPlanId: "teams-seat-annually");

        _stripeAdapter.GetSubscriptionAsync("sub_123").Returns(mockSubscription);
        _pricingClient.ListPremiumPlans().Returns(mockPremiumPlans);
        _pricingClient.GetPlanOrThrow(PlanType.TeamsAnnually).Returns(mockPlan);
        _stripeAdapter.UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>()).Returns(mockSubscription);
        _stripeAdapter.UpdateCustomerAsync(Arg.Any<string>(), Arg.Any<CustomerUpdateOptions>()).Returns(Task.FromResult(new Customer()));
        _organizationRepository.CreateAsync(Arg.Any<Organization>()).Returns(callInfo => Task.FromResult(callInfo.Arg<Organization>()));
        _organizationApiKeyRepository.CreateAsync(Arg.Any<OrganizationApiKey>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationApiKey>()));
        _organizationUserRepository.CreateAsync(Arg.Any<OrganizationUser>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationUser>()));
        _organizationAbilityCacheService.UpsertOrganizationAbilityAsync(Arg.Any<Organization>()).Returns(Task.CompletedTask);
        _userService.SaveUserAsync(user).Returns(Task.CompletedTask);

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", null, PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.Success);
        var organizationId = result.AsT0;
        Assert.NotEqual(Guid.Empty, organizationId);

        await _organizationApiKeyRepository.Received(1).CreateAsync(
            Arg.Is<OrganizationApiKey>(apiKey =>
                apiKey.Type == OrganizationApiKeyType.Default &&
                !string.IsNullOrEmpty(apiKey.ApiKey)));
    }

    [Theory, BitAutoData]
    public async Task Run_CreatesOrganizationUserAsOwnerWithAllPermissions(User user)
    {
        // Arrange
        user.Premium = true;
        user.GatewaySubscriptionId = "sub_123";
        user.GatewayCustomerId = "cus_123";

        var mockSubscription = new Subscription
        {
            Id = "sub_123",
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem { Id = "si_premium", Price = new Price { Id = "premium-annually" } }
                ]
            },
            Metadata = new Dictionary<string, string>()
        };

        var mockPremiumPlans = CreateTestPremiumPlansList();
        var mockPlan = CreateTestPlan(PlanType.TeamsAnnually, stripeSeatPlanId: "teams-seat-annually");

        _stripeAdapter.GetSubscriptionAsync("sub_123").Returns(mockSubscription);
        _pricingClient.ListPremiumPlans().Returns(mockPremiumPlans);
        _pricingClient.GetPlanOrThrow(PlanType.TeamsAnnually).Returns(mockPlan);
        _stripeAdapter.UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>()).Returns(mockSubscription);
        _stripeAdapter.UpdateCustomerAsync(Arg.Any<string>(), Arg.Any<CustomerUpdateOptions>()).Returns(Task.FromResult(new Customer()));
        Organization createdOrganization = null;
        _organizationRepository.CreateAsync(Arg.Do<Organization>(o => createdOrganization = o)).Returns(callInfo => Task.FromResult(callInfo.Arg<Organization>()));
        _organizationApiKeyRepository.CreateAsync(Arg.Any<OrganizationApiKey>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationApiKey>()));
        _organizationUserRepository.CreateAsync(Arg.Any<OrganizationUser>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationUser>()));
        _organizationAbilityCacheService.UpsertOrganizationAbilityAsync(Arg.Any<Organization>()).Returns(Task.CompletedTask);
        _userService.SaveUserAsync(user).Returns(Task.CompletedTask);

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", null, PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.Success);
        var organizationId = result.AsT0;
        Assert.NotEqual(Guid.Empty, organizationId);

        await _organizationUserRepository.Received(1).CreateAsync(
            Arg.Is<OrganizationUser>(orgUser =>
                orgUser.Id != Guid.Empty &&
                orgUser.OrganizationId == organizationId &&
                orgUser.UserId == user.Id &&
                orgUser.Key == "encrypted-key" &&
                orgUser.Email == null &&
                orgUser.Type == OrganizationUserType.Owner &&
                orgUser.Status == OrganizationUserStatusType.Confirmed &&
                !orgUser.AccessSecretsManager &&
                orgUser.CreationDate == createdOrganization.CreationDate &&
                orgUser.RevisionDate == createdOrganization.CreationDate));
    }

    [Theory, BitAutoData]
    public async Task Run_SetsOrganizationPublicAndPrivateKeys(User user)
    {
        // Arrange
        user.Premium = true;
        user.GatewaySubscriptionId = "sub_123";
        user.GatewayCustomerId = "cus_123";

        var mockSubscription = new Subscription
        {
            Id = "sub_123",
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem { Id = "si_premium", Price = new Price { Id = "premium-annually" } }
                ]
            },
            Metadata = new Dictionary<string, string>()
        };

        var mockPremiumPlans = CreateTestPremiumPlansList();
        var mockPlan = CreateTestPlan(PlanType.TeamsAnnually, stripeSeatPlanId: "teams-seat-annually");

        _stripeAdapter.GetSubscriptionAsync("sub_123").Returns(mockSubscription);
        _pricingClient.ListPremiumPlans().Returns(mockPremiumPlans);
        _pricingClient.GetPlanOrThrow(PlanType.TeamsAnnually).Returns(mockPlan);
        _stripeAdapter.UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>()).Returns(mockSubscription);
        _stripeAdapter.UpdateCustomerAsync(Arg.Any<string>(), Arg.Any<CustomerUpdateOptions>()).Returns(Task.FromResult(new Customer()));
        _organizationRepository.CreateAsync(Arg.Any<Organization>()).Returns(callInfo => Task.FromResult(callInfo.Arg<Organization>()));
        _organizationApiKeyRepository.CreateAsync(Arg.Any<OrganizationApiKey>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationApiKey>()));
        _organizationUserRepository.CreateAsync(Arg.Any<OrganizationUser>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationUser>()));
        _organizationAbilityCacheService.UpsertOrganizationAbilityAsync(Arg.Any<Organization>()).Returns(Task.CompletedTask);
        _userService.SaveUserAsync(user).Returns(Task.CompletedTask);

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "test-public-key", "test-encrypted-private-key", null, PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.Success);

        await _organizationRepository.Received(1).CreateAsync(
            Arg.Is<Organization>(org =>
                org.PublicKey == "test-public-key" &&
                org.PrivateKey == "test-encrypted-private-key"));
    }

    [Theory, BitAutoData]
    public async Task Run_WithCollectionName_CreatesDefaultCollection(User user)
    {
        // Arrange
        user.Premium = true;
        user.GatewaySubscriptionId = "sub_123";
        user.GatewayCustomerId = "cus_123";

        var mockSubscription = new Subscription
        {
            Id = "sub_123",
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem() { Id = "si_premium", Price = new Price { Id = "premium-annually" } }
                ]
            },
            Metadata = new Dictionary<string, string>()
        };

        var mockPremiumPlans = CreateTestPremiumPlansList();
        var mockPlan = CreateTestPlan(PlanType.TeamsAnnually, stripeSeatPlanId: "teams-seat-annually");

        _stripeAdapter.GetSubscriptionAsync("sub_123").Returns(mockSubscription);
        _pricingClient.ListPremiumPlans().Returns(mockPremiumPlans);
        _pricingClient.GetPlanOrThrow(PlanType.TeamsAnnually).Returns(mockPlan);
        _stripeAdapter.UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>()).Returns(mockSubscription);
        _stripeAdapter.UpdateCustomerAsync(Arg.Any<string>(), Arg.Any<CustomerUpdateOptions>()).Returns(Task.FromResult(new Customer()));
        _organizationRepository.CreateAsync(Arg.Any<Organization>()).Returns(callInfo => Task.FromResult(callInfo.Arg<Organization>()));
        _organizationApiKeyRepository.CreateAsync(Arg.Any<OrganizationApiKey>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationApiKey>()));
        _organizationUserRepository.CreateAsync(Arg.Any<OrganizationUser>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationUser>()));
        _collectionRepository.CreateAsync(Arg.Any<Collection>(), Arg.Any<IEnumerable<CollectionAccessSelection>>(), Arg.Any<IEnumerable<CollectionAccessSelection>>()).Returns(callInfo => Task.FromResult(callInfo.Arg<Collection>()));
        _organizationAbilityCacheService.UpsertOrganizationAbilityAsync(Arg.Any<Organization>()).Returns(Task.CompletedTask);
        _userService.SaveUserAsync(user).Returns(Task.CompletedTask);

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", "Default Collection", PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.Success);
        var organizationId = result.AsT0;
        Assert.NotEqual(Guid.Empty, organizationId);

        await _collectionRepository.Received(1).CreateAsync(
            Arg.Is<Collection>(c => c.Name == "Default Collection"),
            Arg.Is<IEnumerable<CollectionAccessSelection>>(x => x == null),
            Arg.Is<IEnumerable<CollectionAccessSelection>>(access =>
                access.Count() == 1 &&
                access.First().Manage == true &&
                access.First().ReadOnly == false &&
                access.First().HidePasswords == false));
    }

    [Theory, BitAutoData]
    public async Task Run_WithoutCollectionName_DoesNotCreateCollection(User user)
    {
        // Arrange
        user.Premium = true;
        user.GatewaySubscriptionId = "sub_123";
        user.GatewayCustomerId = "cus_123";

        var mockSubscription = new Subscription
        {
            Id = "sub_123",
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem { Id = "si_premium", Price = new Price { Id = "premium-annually" } }
                ]
            },
            Metadata = new Dictionary<string, string>()
        };

        var mockPremiumPlans = CreateTestPremiumPlansList();
        var mockPlan = CreateTestPlan(PlanType.TeamsAnnually, stripeSeatPlanId: "teams-seat-annually");

        _stripeAdapter.GetSubscriptionAsync("sub_123").Returns(mockSubscription);
        _pricingClient.ListPremiumPlans().Returns(mockPremiumPlans);
        _pricingClient.GetPlanOrThrow(PlanType.TeamsAnnually).Returns(mockPlan);
        _stripeAdapter.UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>()).Returns(mockSubscription);
        _stripeAdapter.UpdateCustomerAsync(Arg.Any<string>(), Arg.Any<CustomerUpdateOptions>()).Returns(Task.FromResult(new Customer()));
        _organizationRepository.CreateAsync(Arg.Any<Organization>()).Returns(callInfo => Task.FromResult(callInfo.Arg<Organization>()));
        _organizationApiKeyRepository.CreateAsync(Arg.Any<OrganizationApiKey>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationApiKey>()));
        _organizationUserRepository.CreateAsync(Arg.Any<OrganizationUser>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationUser>()));
        _organizationAbilityCacheService.UpsertOrganizationAbilityAsync(Arg.Any<Organization>()).Returns(Task.CompletedTask);
        _userService.SaveUserAsync(user).Returns(Task.CompletedTask);

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", null, PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.Success);
        var organizationId = result.AsT0;
        Assert.NotEqual(Guid.Empty, organizationId);

        await _collectionRepository.DidNotReceive().CreateAsync(
            Arg.Any<Collection>(),
            Arg.Any<IEnumerable<CollectionAccessSelection>>(),
            Arg.Any<IEnumerable<CollectionAccessSelection>>());
    }

    [Theory, BitAutoData]
    public async Task Run_CollectionCreationFails_UpgradeStillSucceeds(User user)
    {
        // Arrange
        user.Premium = true;
        user.GatewaySubscriptionId = "sub_123";
        user.GatewayCustomerId = "cus_123";

        var mockSubscription = new Subscription
        {
            Id = "sub_123",
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem { Id = "si_premium", Price = new Price { Id = "premium-annually" } }
                ]
            },
            Metadata = new Dictionary<string, string>()
        };

        var mockPremiumPlans = CreateTestPremiumPlansList();
        var mockPlan = CreateTestPlan(PlanType.TeamsAnnually, stripeSeatPlanId: "teams-seat-annually");

        _stripeAdapter.GetSubscriptionAsync("sub_123").Returns(mockSubscription);
        _pricingClient.ListPremiumPlans().Returns(mockPremiumPlans);
        _pricingClient.GetPlanOrThrow(PlanType.TeamsAnnually).Returns(mockPlan);
        _stripeAdapter.UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>()).Returns(mockSubscription);
        _stripeAdapter.UpdateCustomerAsync(Arg.Any<string>(), Arg.Any<CustomerUpdateOptions>()).Returns(Task.FromResult(new Customer()));
        _organizationRepository.CreateAsync(Arg.Any<Organization>()).Returns(callInfo => Task.FromResult(callInfo.Arg<Organization>()));
        _organizationApiKeyRepository.CreateAsync(Arg.Any<OrganizationApiKey>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationApiKey>()));
        _organizationUserRepository.CreateAsync(Arg.Any<OrganizationUser>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationUser>()));
        _organizationAbilityCacheService.UpsertOrganizationAbilityAsync(Arg.Any<Organization>()).Returns(Task.CompletedTask);
        _userService.SaveUserAsync(user).Returns(Task.CompletedTask);

        // Mock collection repository to throw exception
        _collectionRepository
            .When(x => x.CreateAsync(
                Arg.Any<Collection>(),
                Arg.Any<IEnumerable<CollectionAccessSelection>>(),
                Arg.Any<IEnumerable<CollectionAccessSelection>>()))
            .Do(_ => throw new InvalidOperationException("Database error"));

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", "Default Collection", PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.Success);
        var organizationId = result.AsT0;
        Assert.NotEqual(Guid.Empty, organizationId);

        // Verify that core upgrade operations still completed successfully
        await _organizationRepository.Received(1).CreateAsync(Arg.Any<Organization>());
        await _organizationUserRepository.Received(1).CreateAsync(Arg.Any<OrganizationUser>());
        await _userService.Received(1).SaveUserAsync(Arg.Is<User>(u =>
            u.Premium == false &&
            u.GatewaySubscriptionId == null));

        // Verify collection creation was attempted
        await _collectionRepository.Received(1).CreateAsync(
            Arg.Any<Collection>(),
            Arg.Any<IEnumerable<CollectionAccessSelection>>(),
            Arg.Any<IEnumerable<CollectionAccessSelection>>());
    }

    [Theory, BitAutoData]
    public async Task Run_WithNoTaxId_DoesNotCreateTaxId(User user)
    {
        // Arrange
        user.Premium = true;
        user.GatewaySubscriptionId = "sub_123";
        user.GatewayCustomerId = "cus_123";

        var mockSubscription = new Subscription
        {
            Id = "sub_123",
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem { Id = "si_premium", Price = new Price { Id = "premium-annually" } }
                ]
            },
            Metadata = new Dictionary<string, string>()
        };

        var mockPremiumPlans = CreateTestPremiumPlansList();
        var mockPlan = CreateTestPlan(PlanType.TeamsAnnually, stripeSeatPlanId: "teams-seat-annually");

        _stripeAdapter.GetSubscriptionAsync("sub_123").Returns(mockSubscription);
        _pricingClient.ListPremiumPlans().Returns(mockPremiumPlans);
        _pricingClient.GetPlanOrThrow(PlanType.TeamsAnnually).Returns(mockPlan);
        _stripeAdapter.UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>()).Returns(mockSubscription);
        _stripeAdapter.UpdateCustomerAsync(Arg.Any<string>(), Arg.Any<CustomerUpdateOptions>()).Returns(Task.FromResult(new Customer()));
        _organizationRepository.CreateAsync(Arg.Any<Organization>()).Returns(callInfo => Task.FromResult(callInfo.Arg<Organization>()));
        _organizationApiKeyRepository.CreateAsync(Arg.Any<OrganizationApiKey>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationApiKey>()));
        _organizationUserRepository.CreateAsync(Arg.Any<OrganizationUser>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationUser>()));
        _organizationAbilityCacheService.UpsertOrganizationAbilityAsync(Arg.Any<Organization>()).Returns(Task.CompletedTask);
        _userService.SaveUserAsync(user).Returns(Task.CompletedTask);

        var billingAddress = new Core.Billing.Payment.Models.BillingAddress
        {
            Country = "US",
            PostalCode = "12345",
            TaxId = null
        };

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", "Default Collection", PlanType.TeamsAnnually, billingAddress);

        // Assert
        Assert.True(result.Success);
        await _stripeAdapter.DidNotReceive().CreateTaxIdAsync(Arg.Any<string>(), Arg.Any<TaxIdCreateOptions>());
    }

    [Theory, BitAutoData]
    public async Task Run_WithTaxId_CreatesOneTaxId(User user)
    {
        // Arrange
        user.Premium = true;
        user.GatewaySubscriptionId = "sub_123";
        user.GatewayCustomerId = "cus_123";

        var mockSubscription = new Subscription
        {
            Id = "sub_123",
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem { Id = "si_premium", Price = new Price { Id = "premium-annually" } }
                ]
            },
            Metadata = new Dictionary<string, string>()
        };

        var mockPremiumPlans = CreateTestPremiumPlansList();
        var mockPlan = CreateTestPlan(PlanType.TeamsAnnually, stripeSeatPlanId: "teams-seat-annually");

        _stripeAdapter.GetSubscriptionAsync("sub_123").Returns(mockSubscription);
        _pricingClient.ListPremiumPlans().Returns(mockPremiumPlans);
        _pricingClient.GetPlanOrThrow(PlanType.TeamsAnnually).Returns(mockPlan);
        _stripeAdapter.UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>()).Returns(mockSubscription);
        _stripeAdapter.UpdateCustomerAsync(Arg.Any<string>(), Arg.Any<CustomerUpdateOptions>()).Returns(Task.FromResult(new Customer()));
        _stripeAdapter.CreateTaxIdAsync(Arg.Any<string>(), Arg.Any<TaxIdCreateOptions>()).Returns(new TaxId());
        _organizationRepository.CreateAsync(Arg.Any<Organization>()).Returns(callInfo => Task.FromResult(callInfo.Arg<Organization>()));
        _organizationApiKeyRepository.CreateAsync(Arg.Any<OrganizationApiKey>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationApiKey>()));
        _organizationUserRepository.CreateAsync(Arg.Any<OrganizationUser>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationUser>()));
        _organizationAbilityCacheService.UpsertOrganizationAbilityAsync(Arg.Any<Organization>()).Returns(Task.CompletedTask);
        _userService.SaveUserAsync(user).Returns(Task.CompletedTask);

        var billingAddress = new Core.Billing.Payment.Models.BillingAddress
        {
            Country = "DE",
            PostalCode = "10115",
            TaxId = new Core.Billing.Payment.Models.TaxID("eu_vat", "DE123456789")
        };

        _taxService.GetStripeTaxCode("DE", "DE123456789").Returns(StripeConstants.TaxIdType.EUVAT);

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", "Default Collection", PlanType.TeamsAnnually, billingAddress);

        // Assert
        Assert.True(result.Success);
        await _stripeAdapter.Received(1).CreateTaxIdAsync(
            "cus_123",
            Arg.Is<TaxIdCreateOptions>(options =>
                options.Type == "eu_vat" &&
                options.Value == "DE123456789"));
    }

    [Theory, BitAutoData]
    public async Task Run_WithPayPalCustomer_SetsDefaultIncompletePaymentBehaviorAndPaysInvoiceViaBraintree(User user)
    {
        // Arrange
        user.Premium = true;
        user.GatewaySubscriptionId = "sub_123";
        user.GatewayCustomerId = "cus_123";

        var mockSubscription = new Subscription
        {
            Id = "sub_123",
            LatestInvoiceId = "in_123",
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem { Id = "si_premium", Price = new Price { Id = "premium-annually" } }
                ]
            },
            Metadata = new Dictionary<string, string>()
        };

        var payPalCustomer = new Customer
        {
            Metadata = new Dictionary<string, string>
            {
                [Bit.Core.Billing.Utilities.BraintreeCustomerIdKey] = "bt_cus_123"
            }
        };

        var mockInvoice = new Invoice { Id = "in_123" };

        _stripeAdapter.GetSubscriptionAsync("sub_123").Returns(mockSubscription);
        _pricingClient.ListPremiumPlans().Returns(CreateTestPremiumPlansList());
        _pricingClient.GetPlanOrThrow(PlanType.TeamsAnnually).Returns(CreateTestPlan(PlanType.TeamsAnnually, stripeSeatPlanId: "teams-seat-annually"));
        _stripeAdapter.UpdateCustomerAsync(Arg.Any<string>(), Arg.Any<CustomerUpdateOptions>()).Returns(payPalCustomer);
        _stripeAdapter.UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>()).Returns(mockSubscription);
        _stripeAdapter.UpdateInvoiceAsync("in_123", Arg.Any<InvoiceUpdateOptions>()).Returns(mockInvoice);
        _braintreeService.PayInvoice(Arg.Any<SubscriberId>(), Arg.Any<Invoice>(), Arg.Any<bool>())
            .Returns(BraintreePaymentOutcome.Paid);
        _organizationRepository.CreateAsync(Arg.Any<Organization>()).Returns(callInfo => Task.FromResult(callInfo.Arg<Organization>()));
        _organizationApiKeyRepository.CreateAsync(Arg.Any<OrganizationApiKey>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationApiKey>()));
        _organizationUserRepository.CreateAsync(Arg.Any<OrganizationUser>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationUser>()));
        _organizationAbilityCacheService.UpsertOrganizationAbilityAsync(Arg.Any<Organization>()).Returns(Task.CompletedTask);
        _userService.SaveUserAsync(user).Returns(Task.CompletedTask);

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", null, PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.Success);
        var organizationId = result.AsT0;

        await _stripeAdapter.Received(1).UpdateSubscriptionAsync(
            "sub_123",
            Arg.Is<SubscriptionUpdateOptions>(opts => opts.PaymentBehavior == "default_incomplete"));

        await _stripeAdapter.Received(1).UpdateInvoiceAsync(
            "in_123",
            Arg.Is<InvoiceUpdateOptions>(opts =>
                opts.AutoAdvance == false &&
                opts.Expand.Contains("customer")));

        await _braintreeService.Received(1).PayInvoice(
            Arg.Is<SubscriberId>(id => id.IsOrganizationId && id.AsT1.Value == organizationId),
            mockInvoice,
            sendPaymentFailedEmail: false);
        await _stripeAdapter.DidNotReceiveWithAnyArgs().VoidInvoiceAsync(default!);
    }

    [Theory, BitAutoData]
    public async Task Run_PayPalDeclined_ReturnsBadRequestAndDoesNotCreateOrganization(User user)
    {
        // Arrange
        ArrangePayPalUpgrade(user, BraintreePaymentOutcome.Declined);

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", "Default Collection", PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.IsT1);
        Assert.Equal(PayPalDeclinedMessage, result.AsT1.Response);
        await AssertUpgradeNotCompletedAsync(user);
        await _braintreeService.Received(1).PayInvoice(
            Arg.Is<SubscriberId>(id => id.IsOrganizationId),
            Arg.Is<Invoice>(invoice => invoice.Id == "in_proration"),
            sendPaymentFailedEmail: false);
    }

    [Theory, BitAutoData]
    public async Task Run_PayPalDeclined_RestoresSubscriptionThenVoidsInvoice(User user)
    {
        // Arrange
        ArrangePayPalUpgrade(user, BraintreePaymentOutcome.Declined);

        // Act
        await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", "Default Collection", PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Received.InOrder(() =>
        {
            _stripeAdapter.UpdateSubscriptionAsync("sub_123", Arg.Is<SubscriptionUpdateOptions>(options =>
                options.ProrationBehavior == StripeConstants.ProrationBehavior.AlwaysInvoice));
            _braintreeService.PayInvoice(Arg.Any<SubscriberId>(), Arg.Any<Invoice>(), Arg.Any<bool>());
            _stripeAdapter.UpdateSubscriptionAsync("sub_123", Arg.Is<SubscriptionUpdateOptions>(options =>
                options.Items.Count == 1 &&
                options.Items[0].Id == "si_premium" &&
                options.Items[0].Price == "premium-annually" &&
                options.Items[0].Quantity == 1 &&
                options.Metadata[StripeConstants.MetadataKeys.UserId] == user.Id.ToString() &&
                options.Metadata[StripeConstants.MetadataKeys.OrganizationId] == string.Empty &&
                options.ProrationBehavior == StripeConstants.ProrationBehavior.None &&
                options.BillingCycleAnchor == SubscriptionBillingCycleAnchor.Unchanged &&
                options.Expand.Contains("discounts.source.coupon") &&
                options.Expand.Contains("customer.discount.source.coupon")));
            _stripeAdapter.VoidInvoiceAsync("in_proration");
        });
    }

    [Theory, BitAutoData]
    public async Task Run_PayPalDeclined_WithStorage_RestoresStorageItem(User user)
    {
        // Arrange
        ArrangePayPalUpgrade(user, BraintreePaymentOutcome.Declined, storageQuantity: 3);

        // Act
        await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", "Default Collection", PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        await _stripeAdapter.Received(1).UpdateSubscriptionAsync("sub_123", Arg.Is<SubscriptionUpdateOptions>(options =>
            options.ProrationBehavior == StripeConstants.ProrationBehavior.None &&
            options.Items.Count == 2 &&
            options.Items.Any(i => i.Id == "si_premium" && i.Price == "premium-annually" && i.Quantity == 1) &&
            options.Items.Any(i => i.Id == null && i.Price == "personal-storage-gb-annually" && i.Quantity == 3)));
    }

    [Theory, BitAutoData]
    public async Task Run_PayPalDeclined_LegacyPremiumPlan_RestoresLegacyPrice(User user)
    {
        // Arrange
        ArrangePayPalUpgrade(user, BraintreePaymentOutcome.Declined,
            seatPriceId: "premium-annually-2020",
            storagePriceId: "personal-storage-gb-annually-2020",
            storageQuantity: 2);

        // Act
        await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", "Default Collection", PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        await _stripeAdapter.Received(1).UpdateSubscriptionAsync("sub_123", Arg.Is<SubscriptionUpdateOptions>(options =>
            options.ProrationBehavior == StripeConstants.ProrationBehavior.None &&
            options.Items.Count == 2 &&
            options.Items.Any(i => i.Id == "si_premium" && i.Price == "premium-annually-2020" && i.Quantity == 1) &&
            options.Items.Any(i => i.Id == null && i.Price == "personal-storage-gb-annually-2020" && i.Quantity == 2)));
    }

    [Theory, BitAutoData]
    public async Task Run_PayPalDeclined_WithSchedule_RecreatesSchedule(User user)
    {
        // Arrange
        var restoredSubscription = ArrangePayPalUpgrade(
            user, BraintreePaymentOutcome.Declined, scheduleId: "sub_sched_123");

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", "Default Collection", PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.IsT1);
        Received.InOrder(() =>
        {
            _priceIncreaseScheduler.Release("cus_123", "sub_123");
            _stripeAdapter.VoidInvoiceAsync("in_proration");
            _priceIncreaseScheduler.ScheduleForSubscription(restoredSubscription);
        });
    }

    [Theory]
    [BitAutoData(StripeConstants.SubscriptionStatus.PastDue)]
    [BitAutoData(StripeConstants.SubscriptionStatus.Unpaid)]
    public async Task Run_SubscriptionOverdue_ReturnsBadRequestBeforeChangingStripe(string status, User user)
    {
        // Arrange
        ArrangeSuccessfulUpgrade(user);
        _stripeAdapter.GetSubscriptionAsync("sub_123").Returns(new Subscription
        {
            Id = "sub_123",
            Status = status,
            Items = new StripeList<SubscriptionItem>
            {
                Data = [new SubscriptionItem { Id = "si_premium", Price = new Price { Id = "premium-annually" } }]
            }
        });

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", "Default Collection", PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.IsT1);
        Assert.Equal(
            "Your Premium subscription has an overdue payment. Please resolve it before upgrading to an Organization plan.",
            result.AsT1.Response);
        await _stripeAdapter.DidNotReceiveWithAnyArgs().UpdateCustomerAsync(default!, default!);
        await _stripeAdapter.DidNotReceiveWithAnyArgs().CreateTaxIdAsync(default!, default!);
        await _stripeAdapter.DidNotReceiveWithAnyArgs().UpdateSubscriptionAsync(default!, default!);
        await _priceIncreaseScheduler.DidNotReceiveWithAnyArgs().Release(default!, default!);
        await _braintreeService.DidNotReceiveWithAnyArgs().PayInvoice(default!, default!);
        await AssertUpgradeNotCompletedAsync(user);
    }

    [Theory]
    [BitAutoData(StripeConstants.SubscriptionStatus.Active)]
    [BitAutoData(StripeConstants.SubscriptionStatus.Trialing)]
    public async Task Run_SubscriptionNotOverdue_CompletesUpgrade(string status, User user)
    {
        // Arrange
        ArrangeSuccessfulUpgrade(user);
        _stripeAdapter.GetSubscriptionAsync("sub_123").Returns(new Subscription
        {
            Id = "sub_123",
            Status = status,
            Items = new StripeList<SubscriptionItem>
            {
                Data = [new SubscriptionItem { Id = "si_premium", Price = new Price { Id = "premium-annually" } }]
            }
        });

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", "Default Collection", PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.Success);
        await _organizationRepository.Received(1).CreateAsync(Arg.Any<Organization>());
    }

    [Theory, BitAutoData]
    public async Task Run_PayPalDeclined_ScheduleNotRecreated_LogsErrorAndStillReturnsBadRequest(User user)
    {
        // Arrange
        var restoredSubscription = ArrangePayPalUpgrade(
            user, BraintreePaymentOutcome.Declined, scheduleId: "sub_sched_123");
        _priceIncreaseScheduler.ScheduleForSubscription(restoredSubscription).Returns(false);

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", "Default Collection", PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.IsT1);
        Assert.Equal(PayPalDeclinedMessage, result.AsT1.Response);
        await _stripeAdapter.Received(1).VoidInvoiceAsync("in_proration");
        _logger.Received(1).Log(
            LogLevel.Error,
            Arg.Any<EventId>(),
            Arg.Is<object>(state =>
                state.ToString()!.Contains("sub_sched_123") &&
                state.ToString()!.Contains("sub_123")),
            null,
            Arg.Any<Func<object, Exception?, string>>());
    }

    [Theory, BitAutoData]
    public async Task Run_PayPalPaymentThrows_ReturnsUnhandledWithoutRestoringOrVoiding(User user)
    {
        // Arrange
        ArrangePayPalUpgrade(user, BraintreePaymentOutcome.Paid);
        var exception = new ConflictException("There was a problem paying for your invoice.");
        _braintreeService.PayInvoice(Arg.Any<SubscriberId>(), Arg.Any<Invoice>(), Arg.Any<bool>())
            .ThrowsAsync(exception);

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", "Default Collection", PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        // A throw is not a decline: the customer may have been charged, so nothing is restored or voided
        Assert.True(result.IsT3);
        Assert.Same(exception, result.AsT3.Exception);
        await _stripeAdapter.Received(1).UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>());
        await _stripeAdapter.DidNotReceiveWithAnyArgs().VoidInvoiceAsync(default!);
        await _priceIncreaseScheduler.DidNotReceiveWithAnyArgs().ScheduleForSubscription(default!);
        await AssertUpgradeNotCompletedAsync(user);
    }

    [Theory, BitAutoData]
    public async Task Run_PayPalDeclined_WithoutSchedule_DoesNotCreateSchedule(User user)
    {
        // Arrange
        ArrangePayPalUpgrade(user, BraintreePaymentOutcome.Declined);

        // Act
        await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", "Default Collection", PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        await _priceIncreaseScheduler.DidNotReceiveWithAnyArgs().ScheduleForSubscription(default!);
    }

    [Theory, BitAutoData]
    public async Task Run_PayPalDeclined_RestoreFails_ReturnsUnhandledAndDoesNotVoid(User user)
    {
        // Arrange
        ArrangePayPalUpgrade(user, BraintreePaymentOutcome.Declined, scheduleId: "sub_sched_123");
        var exception = new StripeException("restore failed");
        _stripeAdapter.UpdateSubscriptionAsync("sub_123", Arg.Is<SubscriptionUpdateOptions>(options =>
                options.ProrationBehavior == StripeConstants.ProrationBehavior.None))
            .ThrowsAsync(exception);

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", "Default Collection", PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.IsT3);
        Assert.Same(exception, result.AsT3.Exception);
        await _stripeAdapter.DidNotReceiveWithAnyArgs().VoidInvoiceAsync(default!);
        await _priceIncreaseScheduler.DidNotReceiveWithAnyArgs().ScheduleForSubscription(default!);
        await AssertUpgradeNotCompletedAsync(user);
        AssertErrorLogged(exception);
    }

    [Theory, BitAutoData]
    public async Task Run_PayPalDeclined_VoidFails_StillReturnsBadRequest(User user)
    {
        // Arrange
        var restoredSubscription = ArrangePayPalUpgrade(
            user, BraintreePaymentOutcome.Declined, scheduleId: "sub_sched_123");
        var exception = new StripeException("void failed");
        _stripeAdapter.VoidInvoiceAsync("in_proration").ThrowsAsync(exception);

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", "Default Collection", PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.IsT1);
        Assert.Equal(PayPalDeclinedMessage, result.AsT1.Response);
        await _priceIncreaseScheduler.Received(1).ScheduleForSubscription(restoredSubscription);
        await AssertUpgradeNotCompletedAsync(user);
        AssertErrorLogged(exception);
    }

    [Theory, BitAutoData]
    public async Task Run_PayPalInvoiceNotEligible_CompletesUpgrade(User user)
    {
        // Arrange
        ArrangePayPalUpgrade(user, BraintreePaymentOutcome.NotEligible);

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", "Default Collection", PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.Success);
        await _organizationRepository.Received(1).CreateAsync(Arg.Any<Organization>());
        await _userService.Received(1).SaveUserAsync(Arg.Is<User>(u => !u.Premium && u.GatewaySubscriptionId == null));
        await _stripeAdapter.Received(1).UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>());
        await _stripeAdapter.DidNotReceiveWithAnyArgs().VoidInvoiceAsync(default!);
    }

    [Theory, BitAutoData]
    public async Task Run_WithTaxId_CustomerAlreadyHasTaxId_DeletesExistingBeforeAdding(User user)
    {
        // Arrange
        ArrangeSuccessfulUpgrade(user);
        _stripeAdapter.UpdateCustomerAsync(Arg.Any<string>(), Arg.Any<CustomerUpdateOptions>()).Returns(new Customer
        {
            TaxIds = new StripeList<TaxId> { Data = [new TaxId { Id = "txi_1" }, new TaxId { Id = "txi_2" }] }
        });

        // Act
        var result = await RunWithGermanTaxIdAsync(user);

        // Assert
        Assert.True(result.Success);
        Received.InOrder(() =>
        {
            _stripeAdapter.UpdateCustomerAsync("cus_123", Arg.Is<CustomerUpdateOptions>(options =>
                options.Expand.Contains("tax_ids")));
            _stripeAdapter.DeleteTaxIdAsync("cus_123", "txi_1");
            _stripeAdapter.DeleteTaxIdAsync("cus_123", "txi_2");
            _stripeAdapter.CreateTaxIdAsync("cus_123", Arg.Is<TaxIdCreateOptions>(options =>
                options.Type == StripeConstants.TaxIdType.EUVAT && options.Value == "DE123456789"));
        });
    }

    [Theory, BitAutoData]
    public async Task Run_WithTaxId_CustomerHasNoTaxId_DeletesNothing(User user)
    {
        // Arrange
        ArrangeSuccessfulUpgrade(user);

        // Act
        var result = await RunWithGermanTaxIdAsync(user);

        // Assert
        Assert.True(result.Success);
        await _stripeAdapter.DidNotReceiveWithAnyArgs().DeleteTaxIdAsync(default!, default!);
        await _stripeAdapter.Received(1).CreateTaxIdAsync("cus_123", Arg.Any<TaxIdCreateOptions>());
    }

    [Theory, BitAutoData]
    public async Task Run_WithSpanishNIF_CreatesBothSpanishNIFAndEUVAT(User user)
    {
        // Arrange
        user.Premium = true;
        user.GatewaySubscriptionId = "sub_123";
        user.GatewayCustomerId = "cus_123";

        var mockSubscription = new Subscription
        {
            Id = "sub_123",
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem { Id = "si_premium", Price = new Price { Id = "premium-annually" } }
                ]
            },
            Metadata = new Dictionary<string, string>()
        };

        var mockPremiumPlans = CreateTestPremiumPlansList();
        var mockPlan = CreateTestPlan(PlanType.TeamsAnnually, stripeSeatPlanId: "teams-seat-annually");

        _stripeAdapter.GetSubscriptionAsync("sub_123").Returns(mockSubscription);
        _pricingClient.ListPremiumPlans().Returns(mockPremiumPlans);
        _pricingClient.GetPlanOrThrow(PlanType.TeamsAnnually).Returns(mockPlan);
        _stripeAdapter.UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>()).Returns(mockSubscription);
        _stripeAdapter.UpdateCustomerAsync(Arg.Any<string>(), Arg.Any<CustomerUpdateOptions>()).Returns(Task.FromResult(new Customer()));
        _stripeAdapter.CreateTaxIdAsync(Arg.Any<string>(), Arg.Any<TaxIdCreateOptions>()).Returns(new TaxId());
        _organizationRepository.CreateAsync(Arg.Any<Organization>()).Returns(callInfo => Task.FromResult(callInfo.Arg<Organization>()));
        _organizationApiKeyRepository.CreateAsync(Arg.Any<OrganizationApiKey>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationApiKey>()));
        _organizationUserRepository.CreateAsync(Arg.Any<OrganizationUser>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationUser>()));
        _organizationAbilityCacheService.UpsertOrganizationAbilityAsync(Arg.Any<Organization>()).Returns(Task.CompletedTask);
        _userService.SaveUserAsync(user).Returns(Task.CompletedTask);

        var billingAddress = new Core.Billing.Payment.Models.BillingAddress
        {
            Country = "ES",
            PostalCode = "28001",
            TaxId = new Core.Billing.Payment.Models.TaxID(StripeConstants.TaxIdType.EUVAT, "A12345678")
        };

        _taxService.GetStripeTaxCode("ES", "A12345678").Returns(StripeConstants.TaxIdType.SpanishNIF);

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", "Default Collection", PlanType.TeamsAnnually, billingAddress);

        // Assert
        Assert.True(result.Success);

        // Verify Spanish NIF was created
        await _stripeAdapter.Received(1).CreateTaxIdAsync(
            "cus_123",
            Arg.Is<TaxIdCreateOptions>(options =>
                options.Type == StripeConstants.TaxIdType.SpanishNIF &&
                options.Value == "A12345678"));

        // Verify EU VAT was created with ES prefix
        await _stripeAdapter.Received(1).CreateTaxIdAsync(
            "cus_123",
            Arg.Is<TaxIdCreateOptions>(options =>
                options.Type == StripeConstants.TaxIdType.EUVAT &&
                options.Value == "ESA12345678"));
    }

    [Theory, BitAutoData]
    public async Task Run_UKTaxIdSentAsEUVAT_CreatesGBVATTaxId(User user)
    {
        // Arrange
        ArrangeSuccessfulUpgrade(user);

        var billingAddress = new Core.Billing.Payment.Models.BillingAddress
        {
            Country = "GB",
            PostalCode = "SW1A 1AA",
            TaxId = new Core.Billing.Payment.Models.TaxID(StripeConstants.TaxIdType.EUVAT, "GB123456789")
        };

        _taxService.GetStripeTaxCode("GB", "GB123456789").Returns("gb_vat");

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", null, PlanType.TeamsAnnually, billingAddress);

        // Assert
        Assert.True(result.Success);
        await _stripeAdapter.Received(1).CreateTaxIdAsync(
            "cus_123",
            Arg.Is<TaxIdCreateOptions>(options =>
                options.Type == "gb_vat" &&
                options.Value == "GB123456789"));
    }

    [Theory, BitAutoData]
    public async Task Run_NorthernIrelandTaxId_CreatesEUVATTaxId(User user)
    {
        // Arrange
        ArrangeSuccessfulUpgrade(user);

        var billingAddress = new Core.Billing.Payment.Models.BillingAddress
        {
            Country = "GB",
            PostalCode = "BT1 5GS",
            TaxId = new Core.Billing.Payment.Models.TaxID("gb_vat", "XI123456789")
        };

        _taxService.GetStripeTaxCode("GB", "XI123456789").Returns(StripeConstants.TaxIdType.EUVAT);

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", null, PlanType.TeamsAnnually, billingAddress);

        // Assert
        Assert.True(result.Success);
        await _stripeAdapter.Received(1).CreateTaxIdAsync(
            "cus_123",
            Arg.Is<TaxIdCreateOptions>(options =>
                options.Type == StripeConstants.TaxIdType.EUVAT &&
                options.Value == "XI123456789"));
    }

    [Theory, BitAutoData]
    public async Task Run_UnderivableTaxId_FallsBackToClientCodeAndWarns(User user)
    {
        // Arrange
        ArrangeSuccessfulUpgrade(user);

        var billingAddress = new Core.Billing.Payment.Models.BillingAddress
        {
            Country = "MK",
            PostalCode = "1000",
            TaxId = new Core.Billing.Payment.Models.TaxID(StripeConstants.TaxIdType.EUVAT, "MK1234567890123")
        };

        _taxService.GetStripeTaxCode("MK", "MK1234567890123").Returns((string?)null);

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", null, PlanType.TeamsAnnually, billingAddress);

        // Assert
        Assert.True(result.Success);
        await _stripeAdapter.Received(1).CreateTaxIdAsync(
            "cus_123",
            Arg.Is<TaxIdCreateOptions>(options =>
                options.Type == StripeConstants.TaxIdType.EUVAT &&
                options.Value == "MK1234567890123"));

        _logger.Received(1).Log(
            LogLevel.Warning,
            Arg.Any<EventId>(),
            Arg.Is<object>(state => state.ToString()!.Contains("MK") &&
                                    state.ToString()!.Contains(StripeConstants.TaxIdType.EUVAT) &&
                                    !state.ToString()!.Contains("MK1234567890123")),
            null,
            Arg.Any<Func<object, Exception?, string>>());
    }

    /// <summary>
    /// Arranges an upgrade for a PayPal customer whose Braintree charge ends with <paramref name="outcome"/>.
    /// Returns the subscription Stripe hands back when the command restores Premium.
    /// </summary>
    private Subscription ArrangePayPalUpgrade(
        User user,
        BraintreePaymentOutcome outcome,
        string seatPriceId = "premium-annually",
        string storagePriceId = "personal-storage-gb-annually",
        long? storageQuantity = null,
        string? scheduleId = null)
    {
        ArrangeSuccessfulUpgrade(user);

        List<SubscriptionItem> items =
            [new() { Id = "si_premium", Price = new Price { Id = seatPriceId }, Quantity = 1 }];
        if (storageQuantity is not null)
        {
            items.Add(new SubscriptionItem
            {
                Id = "si_storage",
                Price = new Price { Id = storagePriceId },
                Quantity = storageQuantity.Value
            });
        }

        _stripeAdapter.GetSubscriptionAsync("sub_123").Returns(new Subscription
        {
            Id = "sub_123",
            LatestInvoiceId = "in_original",
            ScheduleId = scheduleId,
            Items = new StripeList<SubscriptionItem> { Data = items }
        });
        _stripeAdapter.UpdateCustomerAsync(Arg.Any<string>(), Arg.Any<CustomerUpdateOptions>()).Returns(new Customer
        {
            Metadata = new Dictionary<string, string>
            {
                [Bit.Core.Billing.Utilities.BraintreeCustomerIdKey] = "bt_cus_123"
            }
        });

        var restoredSubscription = new Subscription { Id = "sub_123", LatestInvoiceId = "in_proration" };
        _stripeAdapter.UpdateSubscriptionAsync("sub_123", Arg.Is<SubscriptionUpdateOptions>(options =>
                options.ProrationBehavior == StripeConstants.ProrationBehavior.AlwaysInvoice))
            .Returns(new Subscription { Id = "sub_123", LatestInvoiceId = "in_proration" });
        _stripeAdapter.UpdateSubscriptionAsync("sub_123", Arg.Is<SubscriptionUpdateOptions>(options =>
                options.ProrationBehavior == StripeConstants.ProrationBehavior.None))
            .Returns(restoredSubscription);
        _stripeAdapter.UpdateInvoiceAsync("in_proration", Arg.Any<InvoiceUpdateOptions>())
            .Returns(new Invoice { Id = "in_proration" });
        _braintreeService.PayInvoice(Arg.Any<SubscriberId>(), Arg.Any<Invoice>(), Arg.Any<bool>()).Returns(outcome);
        _priceIncreaseScheduler.ScheduleForSubscription(restoredSubscription).Returns(true);

        return restoredSubscription;
    }

    private Task<BillingCommandResult<Guid>> RunWithGermanTaxIdAsync(User user)
    {
        _taxService.GetStripeTaxCode("DE", "DE123456789").Returns(StripeConstants.TaxIdType.EUVAT);

        return _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", null, PlanType.TeamsAnnually,
            new Core.Billing.Payment.Models.BillingAddress
            {
                Country = "DE",
                PostalCode = "10115",
                TaxId = new Core.Billing.Payment.Models.TaxID(StripeConstants.TaxIdType.EUVAT, "DE123456789")
            });
    }

    private async Task AssertUpgradeNotCompletedAsync(User user)
    {
        Assert.True(user.Premium);
        Assert.Equal("cus_123", user.GatewayCustomerId);
        Assert.Equal("sub_123", user.GatewaySubscriptionId);
        await _userService.DidNotReceiveWithAnyArgs().SaveUserAsync(default!);
        await _organizationRepository.DidNotReceiveWithAnyArgs().CreateAsync(default!);
        await _organizationApiKeyRepository.DidNotReceiveWithAnyArgs().CreateAsync(default!);
        await _organizationUserRepository.DidNotReceiveWithAnyArgs().CreateAsync(default(OrganizationUser)!);
        await _organizationAbilityCacheService.DidNotReceiveWithAnyArgs().UpsertOrganizationAbilityAsync(default!);
        await _collectionRepository.DidNotReceiveWithAnyArgs().CreateAsync(default!, default, default);
        Assert.Empty(_pushNotificationService.ReceivedCalls());
    }

    private void AssertErrorLogged(Exception exception) =>
        _logger.Received(1).Log(
            LogLevel.Error,
            Arg.Any<EventId>(),
            Arg.Is<object>(state =>
                state.ToString()!.Contains("sub_123") &&
                state.ToString()!.Contains("in_proration")),
            exception,
            Arg.Any<Func<object, Exception?, string>>());

    private void ArrangeSuccessfulUpgrade(User user)
    {
        user.Premium = true;
        user.GatewaySubscriptionId = "sub_123";
        user.GatewayCustomerId = "cus_123";

        var mockSubscription = new Subscription
        {
            Id = "sub_123",
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem { Id = "si_premium", Price = new Price { Id = "premium-annually" } }
                ]
            },
            Metadata = new Dictionary<string, string>()
        };

        _stripeAdapter.GetSubscriptionAsync("sub_123").Returns(mockSubscription);
        _pricingClient.ListPremiumPlans().Returns(CreateTestPremiumPlansList());
        _pricingClient.GetPlanOrThrow(PlanType.TeamsAnnually)
            .Returns(CreateTestPlan(PlanType.TeamsAnnually, stripeSeatPlanId: "teams-seat-annually"));
        _stripeAdapter.UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>()).Returns(mockSubscription);
        _stripeAdapter.UpdateCustomerAsync(Arg.Any<string>(), Arg.Any<CustomerUpdateOptions>()).Returns(Task.FromResult(new Customer()));
        _stripeAdapter.CreateTaxIdAsync(Arg.Any<string>(), Arg.Any<TaxIdCreateOptions>()).Returns(new TaxId());
        _organizationRepository.CreateAsync(Arg.Any<Organization>()).Returns(callInfo => Task.FromResult(callInfo.Arg<Organization>()));
        _organizationApiKeyRepository.CreateAsync(Arg.Any<OrganizationApiKey>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationApiKey>()));
        _organizationUserRepository.CreateAsync(Arg.Any<OrganizationUser>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationUser>()));
        _organizationAbilityCacheService.UpsertOrganizationAbilityAsync(Arg.Any<Organization>()).Returns(Task.CompletedTask);
        _userService.SaveUserAsync(user).Returns(Task.CompletedTask);
    }

    [Theory, BitAutoData]
    public async Task Run_DoesNotSetTaxExempt(User user)
    {
        user.Premium = true;
        user.GatewaySubscriptionId = "sub_123";
        user.GatewayCustomerId = "cus_123";

        var mockSubscription = new Subscription
        {
            Id = "sub_123",
            Items = new StripeList<SubscriptionItem>
            {
                Data = new List<SubscriptionItem>
                {
                    new()
                    {
                        Id = "si_premium",
                        Price = new Price { Id = "premium-annually" }
                    }
                }
            },
            Metadata = new Dictionary<string, string>()
        };

        var mockPremiumPlans = CreateTestPremiumPlansList();
        var mockPlan = CreateTestPlan(PlanType.TeamsAnnually, stripeSeatPlanId: "teams-seat-annually");

        _stripeAdapter.GetSubscriptionAsync("sub_123").Returns(mockSubscription);
        _pricingClient.ListPremiumPlans().Returns(mockPremiumPlans);
        _pricingClient.GetPlanOrThrow(PlanType.TeamsAnnually).Returns(mockPlan);
        _stripeAdapter.UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>()).Returns(mockSubscription);
        _stripeAdapter.UpdateCustomerAsync(Arg.Any<string>(), Arg.Any<CustomerUpdateOptions>()).Returns(Task.FromResult(new Customer()));
        _organizationRepository.CreateAsync(Arg.Any<Organization>()).Returns(callInfo => Task.FromResult(callInfo.Arg<Organization>()));
        _organizationApiKeyRepository.CreateAsync(Arg.Any<OrganizationApiKey>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationApiKey>()));
        _organizationUserRepository.CreateAsync(Arg.Any<OrganizationUser>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationUser>()));
        _organizationAbilityCacheService.UpsertOrganizationAbilityAsync(Arg.Any<Organization>()).Returns(Task.CompletedTask);
        _userService.SaveUserAsync(user).Returns(Task.CompletedTask);

        var billingAddress = new Core.Billing.Payment.Models.BillingAddress
        {
            Country = "CH",
            PostalCode = "8001",
            TaxId = null
        };

        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", null, PlanType.TeamsAnnually, billingAddress);

        Assert.True(result.IsT0);
        await _stripeAdapter.Received(1).UpdateCustomerAsync(
            "cus_123",
            Arg.Is<CustomerUpdateOptions>(options =>
                options.TaxExempt == null));
        await _stripeAdapter.DidNotReceive().CreateTaxIdAsync(Arg.Any<string>(), Arg.Any<TaxIdCreateOptions>());
    }

    [Theory, BitAutoData]
    public async Task Run_WithNoPaymentMethod_ReturnsBadRequest(User user)
    {
        // Arrange
        user.Premium = true;
        user.GatewaySubscriptionId = "sub_123";
        user.GatewayCustomerId = "cus_123";

        var mockSubscription = new Subscription
        {
            Id = "sub_123",
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem { Id = "si_premium", Price = new Price { Id = "premium-annually" } }
                ]
            },
            Metadata = new Dictionary<string, string>()
        };

        _stripeAdapter.GetSubscriptionAsync("sub_123").Returns(mockSubscription);
        _pricingClient.ListPremiumPlans().Returns(CreateTestPremiumPlansList());
        _pricingClient.GetPlanOrThrow(PlanType.TeamsAnnually).Returns(CreateTestPlan(PlanType.TeamsAnnually, stripeSeatPlanId: "teams-seat-annually"));
        _getPaymentMethodQuery.Run(user).Returns((MaskedPaymentMethod?)null);

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", null, PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.IsT1);
        Assert.Equal("No payment method found for the user. Please add a payment method to upgrade to Organization plan.", result.AsT1.Response);
        await _stripeAdapter.DidNotReceive().UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>());
    }

    [Theory, BitAutoData]
    public async Task Run_WithUnverifiedBankAccount_ReturnsBadRequest(User user)
    {
        // Arrange
        user.Premium = true;
        user.GatewaySubscriptionId = "sub_123";
        user.GatewayCustomerId = "cus_123";

        _getPaymentMethodQuery.Run(user).Returns(new MaskedPaymentMethod(new MaskedBankAccount
        {
            BankName = "Chase",
            Last4 = "6789",
            HostedVerificationUrl = "https://verify.stripe.com/abc"
        }));

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", null, PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.IsT1);
        Assert.Equal("Unverified bank accounts are not supported for upgrading to an Organization plan. Please use a card or PayPal.", result.AsT1.Response);
        await _stripeAdapter.DidNotReceive().GetSubscriptionAsync(Arg.Any<string>());
        await _stripeAdapter.DidNotReceive().UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>());
    }

    [Theory, BitAutoData]
    public async Task Run_WithVerifiedBankAccount_Succeeds(User user)
    {
        // Arrange
        user.Premium = true;
        user.GatewaySubscriptionId = "sub_123";
        user.GatewayCustomerId = "cus_123";

        _getPaymentMethodQuery.Run(user).Returns(new MaskedPaymentMethod(new MaskedBankAccount
        {
            BankName = "Chase",
            Last4 = "6789"
            // No HostedVerificationUrl = verified bank account
        }));

        var mockSubscription = new Subscription
        {
            Id = "sub_123",
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem { Id = "si_premium", Price = new Price { Id = "premium-annually" } }
                ]
            },
            Metadata = new Dictionary<string, string>()
        };

        var mockCustomer = new Customer
        {
            Metadata = new Dictionary<string, string>(),
            InvoiceSettings = new CustomerInvoiceSettings { DefaultPaymentMethodId = "pm_bank" }
        };

        _stripeAdapter.GetSubscriptionAsync("sub_123").Returns(mockSubscription);
        _pricingClient.ListPremiumPlans().Returns(CreateTestPremiumPlansList());
        _pricingClient.GetPlanOrThrow(PlanType.TeamsAnnually).Returns(CreateTestPlan(PlanType.TeamsAnnually, stripeSeatPlanId: "teams-seat-annually"));
        _stripeAdapter.UpdateCustomerAsync(Arg.Any<string>(), Arg.Any<CustomerUpdateOptions>()).Returns(mockCustomer);
        _stripeAdapter.UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>()).Returns(mockSubscription);
        _organizationRepository.CreateAsync(Arg.Any<Organization>()).Returns(callInfo => Task.FromResult(callInfo.Arg<Organization>()));
        _organizationApiKeyRepository.CreateAsync(Arg.Any<OrganizationApiKey>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationApiKey>()));
        _organizationUserRepository.CreateAsync(Arg.Any<OrganizationUser>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationUser>()));
        _organizationAbilityCacheService.UpsertOrganizationAbilityAsync(Arg.Any<Organization>()).Returns(Task.CompletedTask);
        _userService.SaveUserAsync(user).Returns(Task.CompletedTask);

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", null, PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.IsT0);
        await _stripeAdapter.Received(1).UpdateSubscriptionAsync(
            "sub_123",
            Arg.Is<SubscriptionUpdateOptions>(opts => opts.PaymentBehavior == null));
        await _braintreeService.DidNotReceive().PayInvoice(Arg.Any<SubscriberId>(), Arg.Any<Invoice>(), Arg.Any<bool>());
    }

    [Theory, BitAutoData]
    public async Task Run_ReleasesScheduleBeforeUpdate(User user)
    {
        // Arrange
        user.Premium = true;
        user.GatewaySubscriptionId = "sub_123";
        user.GatewayCustomerId = "cus_123";

        var currentPeriodEnd = DateTime.UtcNow.AddMonths(1);
        var mockSubscription = new Subscription
        {
            Id = "sub_123",
            Items = new StripeList<SubscriptionItem>
            {
                Data =
                [
                    new SubscriptionItem
                    {
                        Id = "si_premium",
                        Price = new Price { Id = "premium-annually" },
                        CurrentPeriodEnd = currentPeriodEnd
                    }
                ]
            },
            Metadata = new Dictionary<string, string>()
        };

        var mockPremiumPlans = CreateTestPremiumPlansList();
        var mockPlan = CreateTestPlan(PlanType.TeamsAnnually, stripeSeatPlanId: "teams-seat-annually");

        _stripeAdapter.GetSubscriptionAsync("sub_123").Returns(mockSubscription);
        _pricingClient.ListPremiumPlans().Returns(mockPremiumPlans);
        _pricingClient.GetPlanOrThrow(PlanType.TeamsAnnually).Returns(mockPlan);
        _stripeAdapter.UpdateSubscriptionAsync(Arg.Any<string>(), Arg.Any<SubscriptionUpdateOptions>())
            .Returns(Task.FromResult(mockSubscription));
        _organizationRepository.CreateAsync(Arg.Any<Organization>()).Returns(callInfo => Task.FromResult(callInfo.Arg<Organization>()));
        _organizationApiKeyRepository.CreateAsync(Arg.Any<OrganizationApiKey>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationApiKey>()));
        _organizationUserRepository.CreateAsync(Arg.Any<OrganizationUser>()).Returns(callInfo => Task.FromResult(callInfo.Arg<OrganizationUser>()));
        _organizationAbilityCacheService.UpsertOrganizationAbilityAsync(Arg.Any<Organization>()).Returns(Task.CompletedTask);
        _userService.SaveUserAsync(user).Returns(Task.CompletedTask);

        // Act
        var result = await _command.Run(user, "My Organization", "encrypted-key", "public-key", "encrypted-private-key", null, PlanType.TeamsAnnually, CreateTestBillingAddress());

        // Assert
        Assert.True(result.IsT0);
        await _priceIncreaseScheduler.Received(1).Release("cus_123", "sub_123");
    }
}
