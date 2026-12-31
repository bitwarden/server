using AutoFixture.Xunit2;
using Bit.Api.AdminConsole.Models.Request.Organizations;
using Bit.Api.Billing.Controllers;
using Bit.Api.Models.Request.Organizations;
using Bit.Core;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.Interfaces;
using Bit.Core.AdminConsole.Repositories;
using Bit.Core.Auth.Enums;
using Bit.Core.Auth.Models.Data;
using Bit.Core.Auth.Repositories;
using Bit.Core.Auth.Services;
using Bit.Core.Billing.Commands;
using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Organizations.AnnualUpgradeOffer.Models;
using Bit.Core.Billing.Organizations.AnnualUpgradeOffer.Queries;
using Bit.Core.Billing.Organizations.Commands;
using Bit.Core.Billing.Organizations.Queries;
using Bit.Core.Billing.Organizations.Repositories;
using Bit.Core.Billing.Pricing;
using Bit.Core.Billing.Services;
using Bit.Core.Billing.Subscriptions.Commands;
using Bit.Core.Context;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.Models.Business;
using Bit.Core.Models.Data.Organizations.OrganizationUsers;
using Bit.Core.OrganizationFeatures.OrganizationSubscriptions.Interface;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Core.Test.Billing.Mocks.Plans;
using Bit.CurrentUser;
using NSubstitute;
using NSubstitute.ReturnsExtensions;
using OneOf.Types;
using Stripe;
using Xunit;
using static Bit.Core.Billing.Constants.StripeConstants;
using GlobalSettings = Bit.Core.Settings.GlobalSettings;

namespace Bit.Api.Test.Billing.Controllers;

public class OrganizationsControllerTests : IDisposable
{
    private readonly GlobalSettings _globalSettings;
    private readonly ICurrentContext _currentContext;
    private readonly IOrganizationRepository _organizationRepository;
    private readonly IOrganizationService _organizationService;
    private readonly IOrganizationUserRepository _organizationUserRepository;
    private readonly IStripePaymentService _paymentService;
    private readonly ISsoConfigRepository _ssoConfigRepository;
    private readonly IUserService _userService;
    private readonly IGetCloudOrganizationLicenseQuery _getCloudOrganizationLicenseQuery;
    private readonly ILicensingService _licensingService;
    private readonly IUpdateSecretsManagerSubscriptionCommand _updateSecretsManagerSubscriptionCommand;
    private readonly IUpgradeOrganizationPlanCommand _upgradeOrganizationPlanCommand;
    private readonly IAddSecretsManagerSubscriptionCommand _addSecretsManagerSubscriptionCommand;
    private readonly ISubscriberService _subscriberService;
    private readonly IRemoveOrganizationUserCommand _removeOrganizationUserCommand;
    private readonly IOrganizationInstallationRepository _organizationInstallationRepository;
    private readonly IPricingClient _pricingClient;
    private readonly IReinstateSubscriptionCommand _reinstateSubscriptionCommand;
    private readonly IGetPendingAnnualUpgradeQuery _getPendingAnnualUpgradeQuery;
    private readonly Bitwarden.Server.Sdk.Features.IFeatureService _featureService;
    private readonly ICurrentUserContext _currentUserContext;

    private readonly OrganizationsController _sut;

    public OrganizationsControllerTests()
    {
        _currentContext = Substitute.For<ICurrentContext>();
        _globalSettings = Substitute.For<GlobalSettings>();
        _organizationRepository = Substitute.For<IOrganizationRepository>();
        _organizationService = Substitute.For<IOrganizationService>();
        _organizationUserRepository = Substitute.For<IOrganizationUserRepository>();
        _paymentService = Substitute.For<IStripePaymentService>();
        Substitute.For<IPolicyRepository>();
        _ssoConfigRepository = Substitute.For<ISsoConfigRepository>();
        Substitute.For<ISsoConfigService>();
        _userService = Substitute.For<IUserService>();
        _getCloudOrganizationLicenseQuery = Substitute.For<IGetCloudOrganizationLicenseQuery>();
        _licensingService = Substitute.For<ILicensingService>();
        _updateSecretsManagerSubscriptionCommand = Substitute.For<IUpdateSecretsManagerSubscriptionCommand>();
        _upgradeOrganizationPlanCommand = Substitute.For<IUpgradeOrganizationPlanCommand>();
        _addSecretsManagerSubscriptionCommand = Substitute.For<IAddSecretsManagerSubscriptionCommand>();
        _subscriberService = Substitute.For<ISubscriberService>();
        _removeOrganizationUserCommand = Substitute.For<IRemoveOrganizationUserCommand>();
        _organizationInstallationRepository = Substitute.For<IOrganizationInstallationRepository>();
        _pricingClient = Substitute.For<IPricingClient>();
        _reinstateSubscriptionCommand = Substitute.For<IReinstateSubscriptionCommand>();
        _getPendingAnnualUpgradeQuery = Substitute.For<IGetPendingAnnualUpgradeQuery>();
        _featureService = Substitute.For<Bitwarden.Server.Sdk.Features.IFeatureService>();
        _currentUserContext = Substitute.For<ICurrentUserContext>();

        _sut = new OrganizationsController(
            _organizationRepository,
            _organizationUserRepository,
            _organizationService,
            _userService,
            _paymentService,
            _currentContext,
            _getCloudOrganizationLicenseQuery,
            _globalSettings,
            _licensingService,
            _updateSecretsManagerSubscriptionCommand,
            _upgradeOrganizationPlanCommand,
            _addSecretsManagerSubscriptionCommand,
            _subscriberService,
            _organizationInstallationRepository,
            _pricingClient,
            _reinstateSubscriptionCommand,
            _getPendingAnnualUpgradeQuery,
            _featureService,
            _currentUserContext);
    }

    public void Dispose()
    {
        _sut?.Dispose();
    }

    [Theory, AutoData]
    public async Task OrganizationsController_PostUpgrade_UserCannotEditSubscription_ThrowsNotFoundException(
        Guid organizationId,
        OrganizationUpgradeRequestModel model)
    {
        _currentContext.EditSubscription(organizationId).Returns(false);

        await Assert.ThrowsAsync<NotFoundException>(() => _sut.PostUpgrade(organizationId, model));
    }

    [Theory, AutoData]
    public async Task OrganizationsController_PostUpgrade_NonSMUpgrade_ReturnsCorrectResponse(
        Guid organizationId,
        OrganizationUpgradeRequestModel model,
        bool success,
        string paymentIntentClientSecret)
    {
        model.UseSecretsManager = false;

        _currentContext.EditSubscription(organizationId).Returns(true);

        _upgradeOrganizationPlanCommand.UpgradePlanAsync(organizationId, Arg.Any<OrganizationUpgrade>(), Arg.Any<Guid?>())
            .Returns(new Tuple<bool, string>(success, paymentIntentClientSecret));

        var response = await _sut.PostUpgrade(organizationId, model);

        Assert.Equal(success, response.Success);
        Assert.Equal(paymentIntentClientSecret, response.PaymentIntentClientSecret);
    }

    [Theory, AutoData]
    public async Task OrganizationsController_PostUpgrade_SMUpgrade_ProvidesAccess_ReturnsCorrectResponse(
        Guid organizationId,
        Guid userId,
        OrganizationUpgradeRequestModel model,
        bool success,
        string paymentIntentClientSecret,
        OrganizationUser organizationUser)
    {
        model.UseSecretsManager = true;
        organizationUser.AccessSecretsManager = false;

        _currentContext.EditSubscription(organizationId).Returns(true);

        _upgradeOrganizationPlanCommand.UpgradePlanAsync(organizationId, Arg.Any<OrganizationUpgrade>(), Arg.Any<Guid?>())
            .Returns(new Tuple<bool, string>(success, paymentIntentClientSecret));

        ArrangeOptionalUserId(userId);

        _organizationUserRepository.GetByOrganizationAsync(organizationId, userId).Returns(organizationUser);

        var response = await _sut.PostUpgrade(organizationId, model);

        Assert.Equal(success, response.Success);
        Assert.Equal(paymentIntentClientSecret, response.PaymentIntentClientSecret);

        await _organizationUserRepository.Received(1).ReplaceAsync(Arg.Is<OrganizationUser>(orgUser =>
            orgUser.Id == organizationUser.Id && orgUser.AccessSecretsManager == true));
    }

    [Theory, AutoData]
    public async Task OrganizationsController_PostUpgrade_SMUpgrade_NullOrgUser_ReturnsCorrectResponse(
        Guid organizationId,
        Guid userId,
        OrganizationUpgradeRequestModel model,
        bool success,
        string paymentIntentClientSecret)
    {
        model.UseSecretsManager = true;

        _currentContext.EditSubscription(organizationId).Returns(true);

        _upgradeOrganizationPlanCommand.UpgradePlanAsync(organizationId, Arg.Any<OrganizationUpgrade>(), Arg.Any<Guid?>())
            .Returns(new Tuple<bool, string>(success, paymentIntentClientSecret));

        ArrangeOptionalUserId(userId);

        _organizationUserRepository.GetByOrganizationAsync(organizationId, userId).ReturnsNull();

        var response = await _sut.PostUpgrade(organizationId, model);

        Assert.Equal(success, response.Success);
        Assert.Equal(paymentIntentClientSecret, response.PaymentIntentClientSecret);

        await _organizationUserRepository.DidNotReceiveWithAnyArgs().ReplaceAsync(Arg.Any<OrganizationUser>());
    }

    [Theory, AutoData]
    public async Task PostUpgrade_PassesCallerIdToUpgradeCommand(
        Guid organizationId,
        Guid userId,
        OrganizationUpgradeRequestModel model)
    {
        _currentContext.EditSubscription(organizationId).Returns(true);

        _upgradeOrganizationPlanCommand.UpgradePlanAsync(organizationId, Arg.Any<OrganizationUpgrade>(), Arg.Any<Guid?>())
            .Returns(new Tuple<bool, string>(true, string.Empty));

        ArrangeOptionalUserId(userId);

        await _sut.PostUpgrade(organizationId, model);

        await _upgradeOrganizationPlanCommand.Received(1)
            .UpgradePlanAsync(organizationId, Arg.Any<OrganizationUpgrade>(), userId);
    }

    [Theory, AutoData]
    public async Task PostUpgrade_WithoutUserId_PassesNoIdAndGrantsNoAccess(
        Guid organizationId,
        OrganizationUpgradeRequestModel model,
        OrganizationUser organizationUser)
    {
        model.UseSecretsManager = true;

        _currentContext.EditSubscription(organizationId).Returns(true);

        _upgradeOrganizationPlanCommand.UpgradePlanAsync(organizationId, Arg.Any<OrganizationUpgrade>(), Arg.Any<Guid?>())
            .Returns(new Tuple<bool, string>(true, string.Empty));

        ArrangeOptionalUserId(null);

        _organizationUserRepository.GetByOrganizationAsync(organizationId, Arg.Any<Guid>()).Returns(organizationUser);

        await _sut.PostUpgrade(organizationId, model);

        await _upgradeOrganizationPlanCommand.Received(1)
            .UpgradePlanAsync(organizationId, Arg.Any<OrganizationUpgrade>(), null);
        await _organizationUserRepository.DidNotReceiveWithAnyArgs().ReplaceAsync(Arg.Any<OrganizationUser>());
    }

    [Theory, AutoData]
    public async Task PostSmSubscription_ReturnsCallersOrganization(
        Guid organizationId,
        Guid userId,
        SecretsManagerSubscriptionUpdateRequestModel model,
        Organization organization,
        OrganizationUserOrganizationDetails organizationUserOrganizationDetails)
    {
        _currentContext.EditSubscription(organizationId).Returns(true);
        _organizationRepository.GetByIdAsync(organizationId).Returns(organization);
        _pricingClient.GetPlanOrThrow(organization.PlanType).Returns(new EnterprisePlan(isAnnual: true));

        _currentUserContext.UserId.Returns(userId);

        ArrangeOrganizationDetails(organizationId, userId, organizationUserOrganizationDetails);

        var response = await _sut.PostSmSubscription(organizationId, model);

        Assert.Equal(organizationUserOrganizationDetails.OrganizationId, response.Id);
        Assert.Equal(organizationUserOrganizationDetails.Name, response.Name);
    }

    [Theory, AutoData]
    public async Task PostSubscription_ReturnsCallersOrganization(
        Guid organizationId,
        Guid userId,
        OrganizationSubscriptionUpdateRequestModel model,
        OrganizationUserOrganizationDetails organizationUserOrganizationDetails)
    {
        _currentContext.EditSubscription(organizationId).Returns(true);

        _currentUserContext.UserId.Returns(userId);

        ArrangeOrganizationDetails(organizationId, userId, organizationUserOrganizationDetails);

        var response = await _sut.PostSubscription(organizationId, model);

        Assert.Equal(organizationUserOrganizationDetails.OrganizationId, response.Id);
        Assert.Equal(organizationUserOrganizationDetails.Name, response.Name);
    }

    [Theory, AutoData]
    public async Task OrganizationsController_PostSubscribeSecretsManagerAsync_NullOrg_ThrowsNotFoundException(
        Guid organizationId,
        SecretsManagerSubscribeRequestModel model)
    {
        _organizationRepository.GetByIdAsync(organizationId).ReturnsNull();

        await Assert.ThrowsAsync<NotFoundException>(() => _sut.PostSubscribeSecretsManagerAsync(organizationId, model));
    }

    [Theory, AutoData]
    public async Task OrganizationsController_PostSubscribeSecretsManagerAsync_UserCannotEditSubscription_ThrowsNotFoundException(
        Guid organizationId,
        SecretsManagerSubscribeRequestModel model,
        Organization organization)
    {
        _organizationRepository.GetByIdAsync(organizationId).Returns(organization);

        _currentContext.EditSubscription(organizationId).Returns(false);

        await Assert.ThrowsAsync<NotFoundException>(() => _sut.PostSubscribeSecretsManagerAsync(organizationId, model));
    }

    [Theory, AutoData]
    public async Task OrganizationsController_PostSubscribeSecretsManagerAsync_ProvidesAccess_ReturnsCorrectResponse(
        Guid organizationId,
        SecretsManagerSubscribeRequestModel model,
        Organization organization,
        Guid userId,
        OrganizationUser organizationUser,
        OrganizationUserOrganizationDetails organizationUserOrganizationDetails)
    {
        organizationUser.AccessSecretsManager = false;

        var ssoConfigurationData = new SsoConfigurationData
        {
            MemberDecryptionType = MemberDecryptionType.KeyConnector,
            KeyConnectorUrl = "https://example.com"
        };

        organizationUserOrganizationDetails.Permissions = string.Empty;
        organizationUserOrganizationDetails.SsoConfig = ssoConfigurationData.Serialize();

        _organizationRepository.GetByIdAsync(organizationId).Returns(organization);

        _currentContext.EditSubscription(organizationId).Returns(true);

        _currentUserContext.UserId.Returns(userId);

        _organizationUserRepository.GetByOrganizationAsync(organization.Id, userId).Returns(organizationUser);

        _organizationUserRepository.GetDetailsByUserAsync(userId, organization.Id, OrganizationUserStatusType.Confirmed)
            .Returns(organizationUserOrganizationDetails);

        var response = await _sut.PostSubscribeSecretsManagerAsync(organizationId, model);

        Assert.Equal(response.Id, organizationUserOrganizationDetails.OrganizationId);
        Assert.Equal(response.Name, organizationUserOrganizationDetails.Name);

        await _addSecretsManagerSubscriptionCommand.Received(1)
            .RunAsync(organization, model.AdditionalSmSeats, model.AdditionalServiceAccounts);
        await _organizationUserRepository.Received(1).ReplaceAsync(Arg.Is<OrganizationUser>(orgUser =>
            orgUser.Id == organizationUser.Id && orgUser.AccessSecretsManager == true));
    }

    [Theory, AutoData]
    public async Task OrganizationsController_PostSubscribeSecretsManagerAsync_NullOrgUser_ReturnsCorrectResponse(
        Guid organizationId,
        SecretsManagerSubscribeRequestModel model,
        Organization organization,
        Guid userId,
        OrganizationUserOrganizationDetails organizationUserOrganizationDetails)
    {
        var ssoConfigurationData = new SsoConfigurationData
        {
            MemberDecryptionType = MemberDecryptionType.KeyConnector,
            KeyConnectorUrl = "https://example.com"
        };

        organizationUserOrganizationDetails.Permissions = string.Empty;
        organizationUserOrganizationDetails.SsoConfig = ssoConfigurationData.Serialize();

        _organizationRepository.GetByIdAsync(organizationId).Returns(organization);

        _currentContext.EditSubscription(organizationId).Returns(true);

        _currentUserContext.UserId.Returns(userId);

        _organizationUserRepository.GetByOrganizationAsync(organization.Id, userId).ReturnsNull();

        _organizationUserRepository.GetDetailsByUserAsync(userId, organization.Id, OrganizationUserStatusType.Confirmed)
            .Returns(organizationUserOrganizationDetails);

        var response = await _sut.PostSubscribeSecretsManagerAsync(organizationId, model);

        Assert.Equal(response.Id, organizationUserOrganizationDetails.OrganizationId);
        Assert.Equal(response.Name, organizationUserOrganizationDetails.Name);

        await _addSecretsManagerSubscriptionCommand.Received(1)
            .RunAsync(organization, model.AdditionalSmSeats, model.AdditionalServiceAccounts);
        await _organizationUserRepository.DidNotReceiveWithAnyArgs().ReplaceAsync(Arg.Any<OrganizationUser>());
    }

    [Theory, AutoData]
    public async Task PostReinstate_CallsReinstateCommand(Guid organizationId)
    {
        var organization = new Organization { Id = organizationId, GatewaySubscriptionId = "sub_123" };

        _currentContext.EditSubscription(organizationId).Returns(true);
        _organizationRepository.GetByIdAsync(organizationId).Returns(organization);
        _reinstateSubscriptionCommand
            .Run(organization)
            .Returns(new BillingCommandResult<None>(new None()));

        await _sut.PostReinstate(organizationId);

        await _reinstateSubscriptionCommand.Received(1).Run(organization);
    }

    [Theory, AutoData]
    public async Task PostReinstate_CommandReturnsBadRequest_ThrowsBadRequestException(Guid organizationId)
    {
        var organization = new Organization { Id = organizationId, GatewaySubscriptionId = "sub_123" };

        _currentContext.EditSubscription(organizationId).Returns(true);
        _organizationRepository.GetByIdAsync(organizationId).Returns(organization);
        _reinstateSubscriptionCommand
            .Run(organization)
            .Returns(new BillingCommandResult<None>(new BadRequest("blocked")));

        var exception = await Assert.ThrowsAsync<BadRequestException>(() => _sut.PostReinstate(organizationId));

        Assert.Equal("blocked", exception.Message);
    }

    [Theory, AutoData]
    public async Task PostReinstate_AndOrgNotFound_ThrowsNotFoundException(Guid organizationId)
    {
        _currentContext.EditSubscription(organizationId).Returns(true);
        _organizationRepository.GetByIdAsync(organizationId).ReturnsNull();

        await Assert.ThrowsAsync<NotFoundException>(() => _sut.PostReinstate(organizationId));
    }

    [Theory, AutoData]
    public async Task GetSubscription_CloudOrganizationWithMigrationGrace_PopulatesSmServiceAccountsGrace(
        Guid organizationId,
        Organization organization)
    {
        organization.GatewaySubscriptionId = "sub_123";
        var plan = new EnterprisePlan(isAnnual: true);
        var subscriptionInfo = new SubscriptionInfo
        {
            Subscription = new SubscriptionInfo.BillingSubscription(
                new Subscription { Items = new StripeList<SubscriptionItem> { Data = [] } })
            {
                ServiceAccountGrace = 30
            }
        };

        _currentContext.ViewSubscription(organizationId).Returns(true);
        _currentContext.EditSubscription(organizationId).Returns(true);
        _organizationRepository.GetByIdAsync(organizationId).Returns(organization);
        _pricingClient.GetPlanOrThrow(organization.PlanType).Returns(plan);
        _paymentService.GetSubscriptionAsync(organization).Returns(subscriptionInfo);

        var response = await _sut.GetSubscription(organizationId);

        Assert.Equal(30, response.SmServiceAccountsGrace);
    }

    [Theory]
    [InlineAutoData(true)]
    [InlineAutoData(false)]
    public async Task GetSubscription_MapsSubscriptionChangesBlocked(
        bool subscriptionChangesBlocked,
        Guid organizationId,
        Organization organization)
    {
        organization.GatewaySubscriptionId = "sub_123";
        var subscriptionInfo = new SubscriptionInfo
        {
            Subscription = new SubscriptionInfo.BillingSubscription(
                new Subscription { Items = new StripeList<SubscriptionItem> { Data = [] } })
            {
                SubscriptionChangesBlocked = subscriptionChangesBlocked
            }
        };

        _currentContext.ViewSubscription(organizationId).Returns(true);
        _currentContext.EditSubscription(organizationId).Returns(true);
        _organizationRepository.GetByIdAsync(organizationId).Returns(organization);
        _pricingClient.GetPlanOrThrow(organization.PlanType).Returns(new EnterprisePlan(isAnnual: true));
        _paymentService.GetSubscriptionAsync(organization).Returns(subscriptionInfo);

        var response = await _sut.GetSubscription(organizationId);

        Assert.Equal(subscriptionChangesBlocked, response.SubscriptionChangesBlocked);
    }

    [Theory, AutoData]
    public async Task GetSubscription_CloudOrganizationWithoutGrace_SmServiceAccountsGraceIsZero(
        Guid organizationId,
        Organization organization)
    {
        organization.GatewaySubscriptionId = "sub_123";
        var plan = new EnterprisePlan(isAnnual: true);
        var subscriptionInfo = new SubscriptionInfo
        {
            Subscription = new SubscriptionInfo.BillingSubscription(
                new Subscription { Items = new StripeList<SubscriptionItem> { Data = [] } })
            {
                ServiceAccountGrace = 0
            }
        };

        _currentContext.ViewSubscription(organizationId).Returns(true);
        _currentContext.EditSubscription(organizationId).Returns(true);
        _organizationRepository.GetByIdAsync(organizationId).Returns(organization);
        _pricingClient.GetPlanOrThrow(organization.PlanType).Returns(plan);
        _paymentService.GetSubscriptionAsync(organization).Returns(subscriptionInfo);

        var response = await _sut.GetSubscription(organizationId);

        Assert.Equal(0, response.SmServiceAccountsGrace);
    }

    [Theory, AutoData]
    public async Task GetSubscription_SelfHosted_SmServiceAccountsGraceIsNull(
        Guid organizationId,
        Organization organization)
    {
        _globalSettings.SelfHosted = true;
        _currentContext.ViewSubscription(organizationId).Returns(true);
        _organizationRepository.GetByIdAsync(organizationId).Returns(organization);

        var response = await _sut.GetSubscription(organizationId);

        Assert.Null(response.SmServiceAccountsGrace);
        await _paymentService.DidNotReceiveWithAnyArgs().GetSubscriptionAsync(default);
    }

    [Theory, AutoData]
    public async Task GetSubscription_NoGatewaySubscription_SmServiceAccountsGraceIsNull(
        Guid organizationId,
        Organization organization)
    {
        organization.GatewaySubscriptionId = null;
        var plan = new EnterprisePlan(isAnnual: true);

        _currentContext.ViewSubscription(organizationId).Returns(true);
        _organizationRepository.GetByIdAsync(organizationId).Returns(organization);
        _pricingClient.GetPlanOrThrow(organization.PlanType).Returns(plan);

        var response = await _sut.GetSubscription(organizationId);

        Assert.Null(response.SmServiceAccountsGrace);
        await _paymentService.DidNotReceiveWithAnyArgs().GetSubscriptionAsync(default);
    }

    [Theory, AutoData]
    public async Task GetSubscription_WhenHidingSensitiveData_StillPopulatesSmServiceAccountsGrace(
        Guid organizationId,
        Organization organization)
    {
        organization.GatewaySubscriptionId = "sub_123";
        var plan = new EnterprisePlan(isAnnual: true);
        var subscriptionInfo = new SubscriptionInfo
        {
            Subscription = new SubscriptionInfo.BillingSubscription(
                new Subscription { Items = new StripeList<SubscriptionItem> { Data = [] } })
            {
                ServiceAccountGrace = 30
            }
        };

        _currentContext.ViewSubscription(organizationId).Returns(true);
        _currentContext.EditSubscription(organizationId).Returns(false); // hideSensitiveData = true
        _organizationRepository.GetByIdAsync(organizationId).Returns(organization);
        _pricingClient.GetPlanOrThrow(organization.PlanType).Returns(plan);
        _paymentService.GetSubscriptionAsync(organization).Returns(subscriptionInfo);

        var response = await _sut.GetSubscription(organizationId);

        // Grace is a non-sensitive count and must survive the hideSensitiveData branch...
        Assert.Equal(30, response.SmServiceAccountsGrace);
        // ...while genuinely sensitive data is still hidden.
        Assert.Null(response.BillingEmail);
    }

    [Theory, AutoData]
    public async Task GetSubscription_AttachesPendingAnnualUpgrade_WhenQueryReturnsValue(
        Guid organizationId,
        Organization organization)
    {
        organization.GatewaySubscriptionId = "sub_123";
        var monthlyPlan = new TeamsPlan(false);
        var annualPlan = new TeamsPlan(true);

        _currentContext.ViewSubscription(organizationId).Returns(true);
        _currentContext.EditSubscription(organizationId).Returns(true);
        _organizationRepository.GetByIdAsync(organizationId).Returns(organization);
        _pricingClient.GetPlanOrThrow(organization.PlanType).Returns(monthlyPlan);
        _paymentService.GetSubscriptionAsync(organization).Returns(new SubscriptionInfo
        {
            Subscription = new SubscriptionInfo.BillingSubscription(
                new Subscription { Items = new StripeList<SubscriptionItem> { Data = [] } })
            {
                ScheduleId = "sub_sched_123"
            }
        });

        var effectiveDate = new DateTime(2026, 8, 1, 0, 0, 0, DateTimeKind.Utc);
        _getPendingAnnualUpgradeQuery.Run(organization).Returns(new PendingAnnualUpgrade
        {
            Plan = annualPlan,
            LineItems =
            [
                new SubscriptionInfo.BillingSubscription.BillingSubscriptionItem(
                    new SubscriptionSchedulePhaseItem
                    {
                        Quantity = 5,
                        Price = new Price
                        {
                            Nickname = "Teams (Annually) Seat",
                            UnitAmount = 4800,
                            Recurring = new PriceRecurring { Interval = "year" }
                        }
                    })
            ],
            EffectiveDate = effectiveDate
        });

        var response = await _sut.GetSubscription(organizationId);

        Assert.NotNull(response.PendingAnnualUpgrade);
        Assert.Equal(effectiveDate, response.PendingAnnualUpgrade.EffectiveDate);
        Assert.Equal(PlanType.TeamsAnnually, response.PendingAnnualUpgrade.Plan.Type);
        Assert.Single(response.PendingAnnualUpgrade.LineItems);
    }

    [Theory, AutoData]
    public async Task GetSubscription_PendingAnnualUpgradeNull_WhenQueryReturnsNull(
        Guid organizationId,
        Organization organization)
    {
        organization.GatewaySubscriptionId = "sub_123";
        var monthlyPlan = new TeamsPlan(false);

        _currentContext.ViewSubscription(organizationId).Returns(true);
        _currentContext.EditSubscription(organizationId).Returns(true);
        _organizationRepository.GetByIdAsync(organizationId).Returns(organization);
        _pricingClient.GetPlanOrThrow(organization.PlanType).Returns(monthlyPlan);
        _paymentService.GetSubscriptionAsync(organization).Returns(new SubscriptionInfo
        {
            Subscription = new SubscriptionInfo.BillingSubscription(
                new Subscription { Items = new StripeList<SubscriptionItem> { Data = [] } })
            {
                ScheduleId = "sub_sched_123"
            }
        });
        _getPendingAnnualUpgradeQuery.Run(organization).Returns((PendingAnnualUpgrade)null);

        var response = await _sut.GetSubscription(organizationId);

        Assert.Null(response.PendingAnnualUpgrade);
        await _getPendingAnnualUpgradeQuery.Received(1).Run(organization);
    }

    [Theory, AutoData]
    public async Task GetSubscription_HidesPendingAnnualUpgradeLineItems_WhenSensitiveDataHidden(
        Guid organizationId,
        Organization organization)
    {
        organization.GatewaySubscriptionId = "sub_123";
        var monthlyPlan = new TeamsPlan(false);
        var annualPlan = new TeamsPlan(true);

        _currentContext.ViewSubscription(organizationId).Returns(true);
        _currentContext.EditSubscription(organizationId).Returns(false); // -> hideSensitiveData == true
        _organizationRepository.GetByIdAsync(organizationId).Returns(organization);
        _pricingClient.GetPlanOrThrow(organization.PlanType).Returns(monthlyPlan);
        _paymentService.GetSubscriptionAsync(organization).Returns(new SubscriptionInfo
        {
            Subscription = new SubscriptionInfo.BillingSubscription(
                new Subscription { Items = new StripeList<SubscriptionItem> { Data = [] } })
            {
                ScheduleId = "sub_sched_123"
            }
        });

        var effectiveDate = new DateTime(2026, 8, 1, 0, 0, 0, DateTimeKind.Utc);
        _getPendingAnnualUpgradeQuery.Run(organization).Returns(new PendingAnnualUpgrade
        {
            Plan = annualPlan,
            LineItems =
            [
                new SubscriptionInfo.BillingSubscription.BillingSubscriptionItem(
                    new SubscriptionSchedulePhaseItem
                    {
                        Quantity = 5,
                        Price = new Price
                        {
                            Nickname = "Teams (Annually) Seat",
                            UnitAmount = 4800,
                            Recurring = new PriceRecurring { Interval = "year" }
                        }
                    })
            ],
            EffectiveDate = effectiveDate
        });

        var response = await _sut.GetSubscription(organizationId);

        Assert.NotNull(response.PendingAnnualUpgrade);
        Assert.Null(response.PendingAnnualUpgrade.LineItems);              // hidden
        Assert.Equal(effectiveDate, response.PendingAnnualUpgrade.EffectiveDate); // preserved
        Assert.Equal(PlanType.TeamsAnnually, response.PendingAnnualUpgrade.Plan.Type); // preserved
    }

    [Theory, AutoData]
    public async Task GetSubscription_SkipsPendingAnnualUpgradeQuery_WhenSubscriptionHasNoSchedule(
        Guid organizationId,
        Organization organization)
    {
        organization.GatewaySubscriptionId = "sub_123";
        var monthlyPlan = new TeamsPlan(false);
        var subscriptionInfo = new SubscriptionInfo
        {
            Subscription = new SubscriptionInfo.BillingSubscription(
                new Subscription { Items = new StripeList<SubscriptionItem> { Data = [] } })
            {
                ScheduleId = null
            }
        };

        _currentContext.ViewSubscription(organizationId).Returns(true);
        _currentContext.EditSubscription(organizationId).Returns(true);
        _organizationRepository.GetByIdAsync(organizationId).Returns(organization);
        _pricingClient.GetPlanOrThrow(organization.PlanType).Returns(monthlyPlan);
        _paymentService.GetSubscriptionAsync(organization).Returns(subscriptionInfo);
        // Stub a value the gate must prevent from ever being requested.
        _getPendingAnnualUpgradeQuery.Run(organization).Returns(new PendingAnnualUpgrade
        {
            Plan = new TeamsPlan(true),
            LineItems = [],
            EffectiveDate = new DateTime(2026, 8, 1, 0, 0, 0, DateTimeKind.Utc)
        });

        var response = await _sut.GetSubscription(organizationId);

        Assert.Null(response.PendingAnnualUpgrade);
        await _getPendingAnnualUpgradeQuery.DidNotReceive().Run(Arg.Any<Organization>());
    }

    [Theory, AutoData]
    public async Task GetSubscription_PamOnWithoutPamLine_IsOnPamSalesInitiatedTrial(
        Guid organizationId,
        Organization organization)
    {
        organization.UsePam = true;
        var plan = new EnterprisePlan(isAnnual: true);
        ArrangeCloudSubscription(organizationId, organization, plan,
            PurchasableReferences.PasswordManagerSeat, PurchasableReferences.SecretsManagerSeat);

        var response = await _sut.GetSubscription(organizationId);

        Assert.True(response.IsOnPamSalesInitiatedTrial);
    }

    [Theory]
    [InlineAutoData(true)]
    [InlineAutoData(false)]
    public async Task GetSubscription_PamOnWithPamLine_IsNotOnPamSalesInitiatedTrialOnEitherCadence(
        bool isAnnual,
        Guid organizationId,
        Organization organization)
    {
        organization.UsePam = true;
        var plan = new EnterprisePlan(isAnnual);
        ArrangeCloudSubscription(organizationId, organization, plan,
            PurchasableReferences.PasswordManagerSeat, PurchasableReferences.PrivilegedControlsSeat);

        var response = await _sut.GetSubscription(organizationId);

        Assert.False(response.IsOnPamSalesInitiatedTrial);
    }

    [Theory, AutoData]
    public async Task GetSubscription_PamOffWithPamLine_IsNotOnPamSalesInitiatedTrial(
        Guid organizationId,
        Organization organization)
    {
        organization.UsePam = false;
        var plan = new EnterprisePlan(isAnnual: true);
        ArrangeCloudSubscription(organizationId, organization, plan,
            PurchasableReferences.PasswordManagerSeat, PurchasableReferences.PrivilegedControlsSeat);

        var response = await _sut.GetSubscription(organizationId);

        Assert.False(response.IsOnPamSalesInitiatedTrial);
    }

    [Theory, AutoData]
    public async Task GetSubscription_PamOffWithoutPamLine_IsNotOnPamSalesInitiatedTrialAndSkipsOccupiedSeatQuery(
        Guid organizationId,
        Organization organization)
    {
        organization.UsePam = false;
        var plan = new EnterprisePlan(isAnnual: true);
        ArrangeCloudSubscription(organizationId, organization, plan,
            PurchasableReferences.PasswordManagerSeat, PurchasableReferences.SecretsManagerSeat);

        var response = await _sut.GetSubscription(organizationId);

        Assert.False(response.IsOnPamSalesInitiatedTrial);
        Assert.Equal(organization.PamSeats, response.PamSeats);
        Assert.Equal(organization.MaxAutoscalePamSeats, response.MaxAutoscalePamSeats);
        Assert.Null(response.OccupiedPamSeats);
        await _organizationUserRepository.DidNotReceiveWithAnyArgs().GetOccupiedPamSeatCountByOrganizationIdAsync(default);
    }

    [Theory, AutoData]
    public async Task GetSubscription_PamOn_ReturnsPamSeatsAutoscaleAndOccupiedSeats(
        Guid organizationId,
        Organization organization)
    {
        organization.UsePam = true;
        organization.PamSeats = 12;
        organization.MaxAutoscalePamSeats = 20;
        var plan = new EnterprisePlan(isAnnual: true);
        ArrangeCloudSubscription(organizationId, organization, plan, PurchasableReferences.PrivilegedControlsSeat);
        _organizationUserRepository.GetOccupiedPamSeatCountByOrganizationIdAsync(organization.Id).Returns(7);

        var response = await _sut.GetSubscription(organizationId);

        Assert.Equal(12, response.PamSeats);
        Assert.Equal(20, response.MaxAutoscalePamSeats);
        Assert.Equal(7, response.OccupiedPamSeats);
    }

    [Theory, AutoData]
    public async Task GetSubscription_PamOnPlanWithoutPrivilegedControls_IsNotOnPamSalesInitiatedTrial(
        Guid organizationId,
        Organization organization)
    {
        organization.UsePam = true;
        var plan = new TeamsPlan(true);
        ArrangeCloudSubscription(organizationId, organization, plan, PurchasableReferences.PasswordManagerSeat);

        var response = await _sut.GetSubscription(organizationId);

        Assert.False(response.IsOnPamSalesInitiatedTrial);
    }

    [Theory, AutoData]
    public async Task GetSubscription_WhenHidingSensitiveData_StillPopulatesPamFields(
        Guid organizationId,
        Organization organization)
    {
        organization.UsePam = true;
        var plan = new EnterprisePlan(isAnnual: true);
        ArrangeCloudSubscription(organizationId, organization, plan,
            PurchasableReferences.PasswordManagerSeat, PurchasableReferences.PrivilegedControlsSeat);
        _currentContext.EditSubscription(organizationId).Returns(false); // hideSensitiveData = true
        _organizationUserRepository.GetOccupiedPamSeatCountByOrganizationIdAsync(organization.Id).Returns(7);

        var response = await _sut.GetSubscription(organizationId);

        Assert.Null(response.Subscription.Items);
        Assert.False(response.IsOnPamSalesInitiatedTrial);
        Assert.Equal(7, response.OccupiedPamSeats);
    }

    [Theory]
    [InlineAutoData(true)]
    [InlineAutoData(false)]
    public async Task GetSubscription_NoGatewaySubscription_PamTrialFlagFollowsUsePamAndOccupiedSeatsPopulated(
        bool usePam,
        Guid organizationId,
        Organization organization)
    {
        organization.UsePam = usePam;
        organization.GatewaySubscriptionId = null;
        var plan = new EnterprisePlan(isAnnual: true);

        _currentContext.ViewSubscription(organizationId).Returns(true);
        _organizationRepository.GetByIdAsync(organizationId).Returns(organization);
        _pricingClient.GetPlanOrThrow(organization.PlanType).Returns(plan);
        _organizationUserRepository.GetOccupiedPamSeatCountByOrganizationIdAsync(organization.Id).Returns(3);

        var response = await _sut.GetSubscription(organizationId);

        Assert.Equal(usePam, response.IsOnPamSalesInitiatedTrial);
        Assert.Equal(usePam ? 3 : null, response.OccupiedPamSeats);
        await _paymentService.DidNotReceiveWithAnyArgs().GetSubscriptionAsync(default);
    }

    [Theory, AutoData]
    public async Task GetSubscription_GatewayReturnsNoSubscription_PamOn_IsOnPamSalesInitiatedTrialAndOccupiedSeatsPopulated(
        Guid organizationId,
        Organization organization)
    {
        organization.UsePam = true;
        organization.GatewaySubscriptionId = "sub_123";
        var plan = new EnterprisePlan(isAnnual: true);

        _currentContext.ViewSubscription(organizationId).Returns(true);
        _currentContext.EditSubscription(organizationId).Returns(true);
        _organizationRepository.GetByIdAsync(organizationId).Returns(organization);
        _pricingClient.GetPlanOrThrow(organization.PlanType).Returns(plan);
        _paymentService.GetSubscriptionAsync(organization).Returns(new SubscriptionInfo { Subscription = null });
        _organizationUserRepository.GetOccupiedPamSeatCountByOrganizationIdAsync(organization.Id).Returns(3);

        var response = await _sut.GetSubscription(organizationId);

        Assert.Null(response.Subscription);
        Assert.True(response.IsOnPamSalesInitiatedTrial);
        Assert.Equal(3, response.OccupiedPamSeats);
    }

    [Theory, AutoData]
    public async Task GetSubscription_SelfHosted_PamTrialFlagAndOccupiedSeatsAreNull(
        Guid organizationId,
        Organization organization)
    {
        organization.UsePam = true;
        _globalSettings.SelfHosted = true;
        _currentContext.ViewSubscription(organizationId).Returns(true);
        _organizationRepository.GetByIdAsync(organizationId).Returns(organization);

        var response = await _sut.GetSubscription(organizationId);

        Assert.Null(response.IsOnPamSalesInitiatedTrial);
        Assert.Null(response.OccupiedPamSeats);
        await _organizationUserRepository.DidNotReceiveWithAnyArgs().GetOccupiedPamSeatCountByOrganizationIdAsync(default);
    }

    [Theory, AutoData]
    public async Task GetSubscription_SelfHosted_PamOn_DoesNotReadPlan(
        Guid organizationId,
        Organization organization)
    {
        organization.UsePam = true;
        _globalSettings.SelfHosted = true;
        _currentContext.ViewSubscription(organizationId).Returns(true);
        _organizationRepository.GetByIdAsync(organizationId).Returns(organization);

        var response = await _sut.GetSubscription(organizationId);

        await _pricingClient.DidNotReceiveWithAnyArgs().GetPlanOrThrow(default);
    }

    [Theory, AutoData]
    public async Task GetSubscription_PamBillingFlagOn_PlanCarriesPrivilegedControlsPricing(
        Guid organizationId,
        Organization organization)
    {
        organization.UsePam = true;
        var plan = new EnterprisePlan(isAnnual: true);
        ArrangeCloudSubscription(organizationId, organization, plan, PurchasableReferences.PrivilegedControlsSeat);
        _featureService.IsEnabled(FeatureFlagKeys.PM39883_Pam_Billing_Support).Returns(true);

        var response = await _sut.GetSubscription(organizationId);

        Assert.NotNull(response.Plan.PrivilegedControls);
        Assert.Equal(72, response.Plan.PrivilegedControls.SeatPrice);
    }

    [Theory, AutoData]
    public async Task GetSubscription_PamBillingFlagOff_PlanHidesPrivilegedControlsPricing(
        Guid organizationId,
        Organization organization)
    {
        organization.UsePam = true;
        var plan = new EnterprisePlan(isAnnual: true);
        ArrangeCloudSubscription(organizationId, organization, plan, PurchasableReferences.PrivilegedControlsSeat);
        _featureService.IsEnabled(FeatureFlagKeys.PM39883_Pam_Billing_Support).Returns(false);

        var response = await _sut.GetSubscription(organizationId);

        Assert.Null(response.Plan.PrivilegedControls);
    }

    [Theory, AutoData]
    public async Task GetSubscription_NoGatewaySubscription_PamOn_DoesNotFetchSubscription(
        Guid organizationId,
        Organization organization)
    {
        organization.UsePam = true;
        organization.GatewaySubscriptionId = null;
        var plan = new EnterprisePlan(isAnnual: true);

        _currentContext.ViewSubscription(organizationId).Returns(true);
        _organizationRepository.GetByIdAsync(organizationId).Returns(organization);
        _pricingClient.GetPlanOrThrow(organization.PlanType).Returns(plan);

        var response = await _sut.GetSubscription(organizationId);

        Assert.NotNull(response);
        await _paymentService.DidNotReceiveWithAnyArgs().GetSubscriptionAsync(default);
    }

    private void ArrangeOptionalUserId(Guid? userId)
    {
        _currentUserContext.TryGetUserId(out Arg.Any<Guid>())
            .Returns(call =>
            {
                call[0] = userId ?? Guid.Empty;
                return userId.HasValue;
            });
    }

    private void ArrangeOrganizationDetails(
        Guid organizationId,
        Guid userId,
        OrganizationUserOrganizationDetails organizationUserOrganizationDetails)
    {
        organizationUserOrganizationDetails.Permissions = string.Empty;
        organizationUserOrganizationDetails.SsoConfig = new SsoConfigurationData().Serialize();

        _organizationUserRepository.GetDetailsByUserAsync(userId, organizationId, OrganizationUserStatusType.Confirmed)
            .Returns(organizationUserOrganizationDetails);
    }

    private void ArrangeCloudSubscription(
        Guid organizationId,
        Organization organization,
        Bit.Core.Models.StaticStore.Plan plan,
        params string[] purchasableReferences)
    {
        organization.GatewaySubscriptionId = "sub_123";
        var subscriptionInfo = new SubscriptionInfo
        {
            Subscription = new SubscriptionInfo.BillingSubscription(new Subscription
            {
                Items = new StripeList<SubscriptionItem>
                {
                    Data = purchasableReferences.Select(reference => new SubscriptionItem
                    {
                        Price = new Price
                        {
                            Id = $"price_{reference}",
                            Metadata = new Dictionary<string, string>
                            {
                                [MetadataKeys.PurchasableReference] = reference
                            }
                        },
                        Plan = new Plan { Id = $"price_{reference}", ProductId = $"prod_{reference}" }
                    }).ToList()
                }
            })
        };

        _currentContext.ViewSubscription(organizationId).Returns(true);
        _currentContext.EditSubscription(organizationId).Returns(true);
        _organizationRepository.GetByIdAsync(organizationId).Returns(organization);
        _pricingClient.GetPlanOrThrow(organization.PlanType).Returns(plan);
        _paymentService.GetSubscriptionAsync(organization).Returns(subscriptionInfo);
    }
}
