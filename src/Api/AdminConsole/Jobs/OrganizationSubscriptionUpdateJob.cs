using System.Collections.Immutable;
using Bit.Core;
using Bit.Core.AdminConsole.OrganizationFeatures.Organizations.Interfaces;
using Bit.Core.Billing.Settings;
using Bit.Core.Jobs;
using Bitwarden.Server.Sdk.Features;
using Microsoft.Extensions.Options;
using Quartz;

namespace Bit.Api.AdminConsole.Jobs;

public class OrganizationSubscriptionUpdateJob(ILogger<OrganizationSubscriptionUpdateJob> logger,
    IGetOrganizationSubscriptionsToUpdateQuery query,
    IBulkUpdateOrganizationSubscriptionsCommand command,
    IFeatureService featureService,
    IOptions<BillingCapabilitySettings> billingCapabilitySettings) : BaseJob(logger)
{
    protected override async Task ExecuteJobAsync(IJobExecutionContext _)
    {
        if (!featureService.IsEnabled(FeatureFlagKeys.ScimInviteUserOptimization))
        {
            return;
        }

        if (!billingCapabilitySettings.Value.HasPaymentProcessor)
        {
            logger.LogInformation("OrganizationSubscriptionUpdateJob - SKIPPED: no payment processor is configured");
            return;
        }

        logger.LogInformation("OrganizationSubscriptionUpdateJob - START");

        var organizationSubscriptionsToUpdate =
            (await query.GetOrganizationSubscriptionsToUpdateAsync())
            .ToImmutableList();

        logger.LogInformation("OrganizationSubscriptionUpdateJob - {numberOfOrganizations} organization(s) to update",
            organizationSubscriptionsToUpdate.Count);

        await command.BulkUpdateOrganizationSubscriptionsAsync(organizationSubscriptionsToUpdate);

        logger.LogInformation("OrganizationSubscriptionUpdateJob - COMPLETED");
    }
}
