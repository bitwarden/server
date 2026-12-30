using Bit.Core.AdminConsole.OrganizationFeatures.Organizations.Interfaces;
using Bit.Core.Billing.Organizations.Commands;
using Bit.Core.Billing.Organizations.Queries;
using Bit.Core.Billing.Pricing;
using Bit.Core.Billing.Services;
using Bit.Core.Billing.Subscriptions.Schedules;
using Bit.Core.Billing.Tax.Services;
using Bit.Core.Platform.Mail.Mailer;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Bit.Core.Settings;
using Bit.Subscriptions.Organization.Commands.PrivilegedControls;
using Bit.Subscriptions.Organization.Handlers;
using Bit.Subscriptions.Organization.Queries;
using Bitwarden.Server.Sdk.Environment;
using Bitwarden.Server.Sdk.Features;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;

namespace Bit.Subscriptions.Organization.Test;

public class SubscriptionsOrganizationServiceCollectionExtensionsTests
{
    [Fact]
    public void AddOrganizationSubscriptions_RegistersThePurchasePreviewQueryAndHandler()
    {
        var services = new ServiceCollection();
        services.AddSingleton(Substitute.For<IStripeAdapter>());
        services.AddSingleton(Substitute.For<IPricingClient>());
        services.AddSingleton(Substitute.For<ISubscriptionDiscountService>());
        services.AddSingleton(Substitute.For<ITaxService>());
        services.AddSingleton(Substitute.For<IUserService>());
        services.AddSingleton(Substitute.For<IBitwardenEnvironment>());
        services.AddSingleton(Substitute.For<IFeatureService>());
        services.AddLogging();

        services.AddOrganizationSubscriptions();
        using var scope = services.BuildServiceProvider().CreateScope();

        Assert.IsType<PreviewOrganizationSubscriptionPurchaseQuery>(
            scope.ServiceProvider.GetService<IPreviewOrganizationSubscriptionPurchaseQuery>());
        Assert.NotNull(scope.ServiceProvider.GetService<PreviewOrganizationSubscriptionPurchaseHandler>());
    }

    [Fact]
    public void AddOrganizationSubscriptions_RegistersThePrivilegedControlsTrialQueryAndSeatChangeHandler()
    {
        var services = new ServiceCollection();
        services.AddSingleton(Substitute.For<IPricingClient>());
        services.AddSingleton(Substitute.For<IStripeAdapter>());
        services.AddSingleton(Substitute.For<IOrganizationRepository>());
        services.AddSingleton(Substitute.For<IOrganizationUserRepository>());
        services.AddSingleton(Substitute.For<IUpdateOrganizationSubscriptionCommand>());
        services.AddSingleton(Substitute.For<IReplaceOrganizationAndUpdateCacheCommand>());
        services.AddSingleton(Substitute.For<ISubscriptionChangesBlockedQuery>());
        services.AddSingleton(Substitute.For<IBitwardenEnvironment>());
        services.AddLogging();

        services.AddOrganizationSubscriptions();
        using var scope = services.BuildServiceProvider().CreateScope();

        Assert.IsType<IsOnPrivilegedControlsSalesInitiatedTrialQuery>(
            scope.ServiceProvider.GetService<IIsOnPrivilegedControlsSalesInitiatedTrialQuery>());
        Assert.NotNull(scope.ServiceProvider.GetService<ChangePrivilegedControlsSeatsHandler>());
    }

    [Fact]
    public void AddOrganizationSubscriptions_RegistersTheAutoscalePrivilegedControlsSeatsCommandAsScoped()
    {
        var services = new ServiceCollection();

        services.AddOrganizationSubscriptions();

        var descriptor = Assert.Single(
            services, d => d.ServiceType == typeof(IAutoscalePrivilegedControlsSeatsCommand));
        Assert.Equal(typeof(AutoscalePrivilegedControlsSeatsCommand), descriptor.ImplementationType);
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
    }

    [Fact]
    public void AddOrganizationSubscriptions_RegistersPurchasePrivilegedControlsHandler()
    {
        var services = new ServiceCollection();
        services.AddSingleton(Substitute.For<IStripeAdapter>());
        services.AddSingleton(Substitute.For<IPricingClient>());
        services.AddSingleton(Substitute.For<ISubscriptionDiscountService>());
        services.AddSingleton(Substitute.For<ITaxService>());
        services.AddSingleton(Substitute.For<IUserService>());
        services.AddSingleton(Substitute.For<IBitwardenEnvironment>());
        services.AddSingleton(Substitute.For<IOrganizationRepository>());
        services.AddSingleton(Substitute.For<IOrganizationUserRepository>());
        services.AddSingleton(Substitute.For<IReplaceOrganizationAndUpdateCacheCommand>());
        services.AddSingleton(Substitute.For<IUpdateOrganizationSubscriptionCommand>());
        services.AddLogging();

        services.AddOrganizationSubscriptions();
        using var scope = services.BuildServiceProvider().CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetService<PurchasePrivilegedControlsHandler>());
    }

    [Fact]
    public void AddOrganizationSubscriptions_RegistersRemovePrivilegedControlsHandler()
    {
        var services = new ServiceCollection();
        services.AddSingleton(Substitute.For<IPricingClient>());
        services.AddSingleton(Substitute.For<IStripeAdapter>());
        services.AddSingleton(Substitute.For<IOrganizationRepository>());
        services.AddSingleton(Substitute.For<IUpdateOrganizationSubscriptionCommand>());
        services.AddSingleton(Substitute.For<IReplaceOrganizationAndUpdateCacheCommand>());
        services.AddSingleton(Substitute.For<IBitwardenEnvironment>());
        services.AddLogging();

        services.AddOrganizationSubscriptions();
        using var scope = services.BuildServiceProvider().CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetService<RemovePrivilegedControlsHandler>());
    }

    [Fact]
    public void AddPrivilegedControlsSeatAutoscaling_ResolvesReserveAutoscaleRevertAndSeatNeededEmailCommands()
    {
        var services = new ServiceCollection();
        services.AddSingleton(Substitute.For<IStripeAdapter>());
        services.AddSingleton(Substitute.For<IPricingClient>());
        services.AddSingleton(Substitute.For<IReplaceOrganizationAndUpdateCacheCommand>());
        services.AddSingleton(Substitute.For<ICountNewPamSeatsRequiredQuery>());
        services.AddSingleton(Substitute.For<IOrganizationUserRepository>());
        services.AddSingleton(Substitute.For<IUpdateOrganizationSubscriptionCommand>());
        services.AddSingleton(Substitute.For<IMailer>());
        services.AddSingleton(Substitute.For<IGlobalSettings>());
        services.AddSingleton(Substitute.For<IBitwardenEnvironment>());
        services.AddSingleton(Substitute.For<IFeatureService>());
        services.AddLogging();

        services.AddPrivilegedControlsSeatAutoscaling();
        using var scope = services.BuildServiceProvider().CreateScope();

        Assert.IsType<AutoscalePrivilegedControlsSeatsCommand>(
            scope.ServiceProvider.GetService<IAutoscalePrivilegedControlsSeatsCommand>());
        Assert.IsType<RevertPrivilegedControlsSeatsCommand>(
            scope.ServiceProvider.GetService<IRevertPrivilegedControlsSeatsCommand>());
        Assert.IsType<ReservePrivilegedControlsSeatsCommand>(
            scope.ServiceProvider.GetService<IReservePrivilegedControlsSeatsCommand>());
        Assert.IsType<SendPrivilegedControlsSeatNeededEmailCommand>(
            scope.ServiceProvider.GetService<ISendPrivilegedControlsSeatNeededEmailCommand>());
    }

    [Fact]
    public void AddPrivilegedControlsSeatAutoscaling_ResolvesValidatePrivilegedControlsSeatReservationQuery()
    {
        var services = new ServiceCollection();
        services.AddSingleton(Substitute.For<ICountNewPamSeatsRequiredQuery>());
        services.AddSingleton(Substitute.For<IOrganizationUserRepository>());
        services.AddSingleton(Substitute.For<IStripeAdapter>());
        services.AddSingleton(Substitute.For<IPricingClient>());
        services.AddSingleton(Substitute.For<IBitwardenEnvironment>());
        services.AddSingleton(Substitute.For<IFeatureService>());
        services.AddLogging();

        services.AddPrivilegedControlsSeatAutoscaling();
        using var scope = services.BuildServiceProvider().CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetService<IValidatePrivilegedControlsSeatReservationQuery>());
    }
}
