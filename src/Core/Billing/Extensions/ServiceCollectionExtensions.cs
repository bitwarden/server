using Bit.Core.Billing.Licenses;
using Bit.Core.Billing.Licenses.Extensions;
using Bit.Core.Billing.Organizations.AnnualUpgradeOffer.Commands;
using Bit.Core.Billing.Organizations.AnnualUpgradeOffer.Queries;
using Bit.Core.Billing.Organizations.Commands;
using Bit.Core.Billing.Organizations.PlanMigration.Commands;
using Bit.Core.Billing.Organizations.PlanMigration.Queries;
using Bit.Core.Billing.Organizations.PlanMigration.Services;
using Bit.Core.Billing.Organizations.PlanMigration.Utilities;
using Bit.Core.Billing.Organizations.Queries;
using Bit.Core.Billing.Organizations.Services;
using Bit.Core.Billing.Payment;
using Bit.Core.Billing.Portal.Commands;
using Bit.Core.Billing.Premium.Commands;
using Bit.Core.Billing.Premium.Queries;
using Bit.Core.Billing.Premium.Services;
using Bit.Core.Billing.Pricing;
using Bit.Core.Billing.Services;
using Bit.Core.Billing.Services.Implementations;
using Bit.Core.Billing.Settings;
using Bit.Core.Billing.Subscriptions.Commands;
using Bit.Core.Billing.Subscriptions.Queries;
using Bit.Core.Billing.Subscriptions.Schedules;
using Bit.Core.Billing.Tax.Services;
using Bit.Core.Billing.Tax.Services.Implementations;
using Bit.Core.Services;
using Bit.Core.Services.Implementations;

namespace Bit.Core.Billing.Extensions;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

public static class ServiceCollectionExtensions
{
    public static void AddBillingOperations(this IServiceCollection services, IConfiguration configuration)
    {
        var capability = BillingCapabilitySettings.FromConfiguration(configuration);
        services.AddBillingCapability(capability);

        services.AddSingleton<ITaxService, TaxService>();
        services.AddTransient<IOrganizationBillingService, OrganizationBillingService>();
        services.AddTransient<IPremiumUserBillingService, PremiumUserBillingService>();
        services.AddTransient<ISubscriberService, SubscriberService>();
        services.AddLicenseServices();
        services.AddLicenseOperations();
        services.AddPricingClient(capability);
        services.AddTransient<ISubscriptionScheduleCreator, SubscriptionScheduleCreator>();
        services.AddTransient<IPriceIncreaseScheduler, PriceIncreaseScheduler>();
        services.AddTransient<ISubscriptionChangesBlockedQuery, SubscriptionChangesBlockedQuery>();
        services.AddTransient<IBusinessPlanRenewalNotificationService, BusinessPlanRenewalNotificationService>();
        services.AddTransient<IBusinessPlanMigrationCoordinator, BusinessPlanMigrationCoordinator>();
        services.AddPaymentOperations();
        services.AddOrganizationLicenseCommandsQueries();
        services.AddPremiumCommands();
        services.AddPremiumQueries();
        services.AddTransient<IGetOrganizationMetadataQuery, GetOrganizationMetadataQuery>();
        services.AddTransient<IGetOrganizationWarningsQuery, GetOrganizationWarningsQuery>();
        services.AddTransient<ICountNewPamSeatsRequiredQuery, CountNewPamSeatsRequiredQuery>();
        services.AddTransient<IGetCohortAssignmentStateQuery, GetCohortAssignmentStateQuery>();
        services.AddTransient<IExportCohortAssignmentsQuery, ExportCohortAssignmentsQuery>();
        services.AddTransient<IRestartSubscriptionCommand, RestartSubscriptionCommand>();
        services.AddTransient<IGetOrganizationRestartQuery, GetOrganizationRestartQuery>();
        services.AddTransient<IGetBitwardenSubscriptionQuery, GetBitwardenSubscriptionQuery>();
        services.AddTransient<IReinstateSubscriptionCommand, ReinstateSubscriptionCommand>();
        services.AddTransient<IBraintreeService, BraintreeService>();
        services.AddTransient<IAddSecretsManagerSubscriptionCommand, AddSecretsManagerSubscriptionCommand>();
        services.AddTransient<IUpdateOrganizationSubscriptionCommand, UpdateOrganizationSubscriptionCommand>();
        services.TryAddTransient<IExtendOrganizationTrialCommand, ExtendOrganizationTrialCommand>();
        services.TryAddTransient<IGetOrganizationTrialQuery, GetOrganizationTrialQuery>();
        services.AddTransient<IUpgradeOrganizationPlanVNextCommand, UpgradeOrganizationPlanVNextCommand>();
        services.AddTransient<ICreateBillingPortalSessionCommand, CreateBillingPortalSessionCommand>();
        services.AddTransient<IGetChurnOfferCohortMembershipQuery, GetChurnOfferCohortMembershipQuery>();
        services.AddTransient<IGetAnnualUpgradeOfferQuery, GetAnnualUpgradeOfferQuery>();
        services.AddTransient<IGetPendingAnnualUpgradeQuery, GetPendingAnnualUpgradeQuery>();
        services.AddTransient<IRedeemAnnualUpgradeOfferCommand, RedeemAnnualUpgradeOfferCommand>();
        services.AddTransient<IGetChurnMitigationOfferQuery, GetChurnMitigationOfferQuery>();
        services.AddTransient<IRedeemChurnMitigationOfferCommand, RedeemChurnMitigationOfferCommand>();
        services.AddScoped<ICohortBulkAssignmentCsvParser, CohortBulkAssignmentCsvParser>();
        services.AddScoped<IBulkSyncCohortAssignmentsCommand, BulkSyncCohortAssignmentsCommand>();
    }

    private static void AddBillingCapability(this IServiceCollection services, BillingCapabilitySettings capability)
    {
        services.AddOptions<BillingCapabilitySettings>()
            .Configure(options => options.HasPaymentProcessor = capability.HasPaymentProcessor);
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, BillingCapabilityStartupLogger>());
    }

    private static void AddOrganizationLicenseCommandsQueries(this IServiceCollection services)
    {
        services.AddScoped<IGetCloudOrganizationLicenseQuery, GetCloudOrganizationLicenseQuery>();
        services.AddScoped<IGetSelfHostedOrganizationLicenseQuery, GetSelfHostedOrganizationLicenseQuery>();
        services.AddScoped<IUpdateOrganizationLicenseCommand, UpdateOrganizationLicenseCommand>();
    }

    private static void AddPremiumCommands(this IServiceCollection services)
    {
        services.AddScoped<ICreatePremiumCloudHostedSubscriptionCommand, CreatePremiumCloudHostedSubscriptionCommand>();
        services.AddScoped<ICreatePremiumSelfHostedSubscriptionCommand, CreatePremiumSelfHostedSubscriptionCommand>();
        services.AddScoped<IUpdatePremiumStorageCommand, UpdatePremiumStorageCommand>();
        services.AddScoped<IUpgradePremiumToOrganizationCommand, UpgradePremiumToOrganizationCommand>();
        services.AddScoped<IRestoreExistingPremiumSubscriptionCommand, RestoreExistingPremiumSubscriptionCommand>();
    }

    private static void AddPremiumQueries(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IHasPremiumAccessQuery, HasPremiumAccessQuery>();
        services.TryAddSingleton<ReversePremiumTrialEnrollmentMetrics>();
        services.TryAddScoped<IReversePremiumTrialEnrollment, ReversePremiumTrialEnrollment>();
    }
}
