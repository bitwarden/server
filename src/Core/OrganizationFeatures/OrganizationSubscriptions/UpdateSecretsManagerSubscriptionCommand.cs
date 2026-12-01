// FIXME: Update this file to be null safe and then delete the line below
#nullable disable

using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.OrganizationFeatures.Organizations.Interfaces;
using Bit.Core.Billing.Constants;
using Bit.Core.Billing.Enums;
using Bit.Core.Billing.Extensions;
using Bit.Core.Billing.Organizations;
using Bit.Core.Billing.Organizations.Commands;
using Bit.Core.Billing.Organizations.Models;
using Bit.Core.Billing.Services;
using Bit.Core.Billing.Subscriptions.Schedules;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.Models.Business;
using Bit.Core.OrganizationFeatures.OrganizationSubscriptions.Interface;
using Bit.Core.Repositories;
using Bit.Core.SecretsManager.Repositories;
using Bit.Core.Services;
using Bit.Core.Settings;
using Microsoft.Extensions.Logging;
using Stripe;

namespace Bit.Core.OrganizationFeatures.OrganizationSubscriptions;

public class UpdateSecretsManagerSubscriptionCommand : IUpdateSecretsManagerSubscriptionCommand
{
    private readonly IOrganizationUserRepository _organizationUserRepository;
    private readonly IStripePaymentService _paymentService;
    private readonly IMailService _mailService;
    private readonly ILogger<UpdateSecretsManagerSubscriptionCommand> _logger;
    private readonly IServiceAccountRepository _serviceAccountRepository;
    private readonly IGlobalSettings _globalSettings;
    private readonly IReplaceOrganizationAndUpdateCacheCommand _replaceOrganizationAndUpdateCacheCommand;
    private readonly Bitwarden.Server.Sdk.Features.IFeatureService _featureService;
    private readonly IUpdateOrganizationSubscriptionCommand _updateOrganizationSubscriptionCommand;
    private readonly IStripeAdapter _stripeAdapter;
    private readonly ISubscriptionChangesBlockedQuery _subscriptionChangesBlockedQuery;

    public UpdateSecretsManagerSubscriptionCommand(
        IOrganizationUserRepository organizationUserRepository,
        IStripePaymentService paymentService,
        IMailService mailService,
        ILogger<UpdateSecretsManagerSubscriptionCommand> logger,
        IServiceAccountRepository serviceAccountRepository,
        IGlobalSettings globalSettings,
        IReplaceOrganizationAndUpdateCacheCommand replaceOrganizationAndUpdateCacheCommand,
        IUpdateOrganizationSubscriptionCommand updateOrganizationSubscriptionCommand,
        Bitwarden.Server.Sdk.Features.IFeatureService featureService,
        IStripeAdapter stripeAdapter,
        ISubscriptionChangesBlockedQuery subscriptionChangesBlockedQuery)
    {
        _organizationUserRepository = organizationUserRepository;
        _paymentService = paymentService;
        _mailService = mailService;
        _logger = logger;
        _serviceAccountRepository = serviceAccountRepository;
        _globalSettings = globalSettings;
        _replaceOrganizationAndUpdateCacheCommand = replaceOrganizationAndUpdateCacheCommand;
        _updateOrganizationSubscriptionCommand = updateOrganizationSubscriptionCommand;
        _featureService = featureService;
        _stripeAdapter = stripeAdapter;
        _subscriptionChangesBlockedQuery = subscriptionChangesBlockedQuery;
    }

    public async Task UpdateSubscriptionAsync(SecretsManagerSubscriptionUpdate update)
    {
        await ValidateUpdateAsync(update);

        await ThrowIfLimitOnlyChangeIsBlockedAsync(update);

        await FinalizeSubscriptionAdjustmentAsync(update);

        await ValidateAutoScaleLimitsAsync(update);
    }

    /// <summary>
    /// Seat and machine account changes are checked when they update the Stripe subscription. A change to only the
    /// autoscale limits never calls Stripe, so it needs its own check.
    /// </summary>
    private async Task ThrowIfLimitOnlyChangeIsBlockedAsync(SecretsManagerSubscriptionUpdate update)
    {
        var limitOnlyChange = !update.SmSeatsChanged && !update.SmServiceAccountsChanged &&
                              (update.MaxAutoscaleSmSeatsChanged || update.MaxAutoscaleSmServiceAccountsChanged);

        if (limitOnlyChange && await _subscriptionChangesBlockedQuery.Run(update.Organization))
        {
            throw new BadRequestException(SubscriptionChangesBlockedErrors.Message);
        }
    }

    private async Task FinalizeSubscriptionAdjustmentAsync(SecretsManagerSubscriptionUpdate update)
    {
        if (_featureService.IsEnabled(FeatureFlagKeys.PM32581_UseUpdateOrganizationSubscriptionCommand))
        {
            if (update.SmSeatsChanged || update.SmServiceAccountsChanged)
            {
                Subscription subscription;
                try
                {
                    subscription = await _stripeAdapter.GetSubscriptionAsync(
                        update.Organization.GatewaySubscriptionId,
                        new SubscriptionGetOptions { Expand = ["customer", "customer.discount.source.coupon", "test_clock", "schedule"] });
                }
                catch (StripeException stripeException) when (stripeException.StripeError?.Code == StripeConstants.ErrorCodes.ResourceMissing)
                {
                    _logger.LogError(
                        "Subscription ({SubscriptionId}) for organization ({OrganizationId}) was not found",
                        update.Organization.GatewaySubscriptionId, update.Organization.Id);
                    throw new BadRequestException("We couldn't find your subscription.");
                }

                update.ServiceAccountGrace = subscription.GetMigrationGraceServiceAccounts();

                var builder = OrganizationSubscriptionChangeSet.Builder(update.Plan);

                if (update.SmSeatsChanged)
                {
                    builder.UpdateSecretsManagerSeats(update.SmSeatsExcludingBase);
                }

                if (update.SmServiceAccountsChanged)
                {
                    // The free ceiling is the plan's base allotment plus any migration grace. At or
                    // below the ceiling there is no additional service-account line item to update, so
                    // the change is an Add; above the ceiling the line item exists and the change is an
                    // Update (Update with quantity 0 deletes it).
                    var serviceAccountCeiling = update.Plan.SecretsManager.BaseServiceAccount + update.ServiceAccountGrace;

                    if (update.Organization.SmServiceAccounts > serviceAccountCeiling)
                    {
                        builder.UpdateServiceAccounts(update.SmServiceAccountsExcludingBase);
                    }
                    else if (update.SmServiceAccountsExcludingBase > 0)
                    {
                        // Guard against AddServiceAccounts(0): adding a zero-quantity line item when
                        // none exists is invalid. A zero excluding-base quantity means nothing to bill.
                        builder.AddServiceAccounts(update.SmServiceAccountsExcludingBase);
                    }
                }

                var changeSet = builder.Build();
                if (changeSet.Changes.Any())
                {
                    var result = await _updateOrganizationSubscriptionCommand.Run(update.Organization, changeSet, subscription);
                    result.GetValueOrThrowHttpException();
                }
            }
        }
        else
        {
            if (update.SmSeatsChanged)
            {
                await _paymentService.AdjustSmSeatsAsync(update.Organization, update.Plan, update.SmSeatsExcludingBase);

                // TODO: call ReferenceEventService - see AC-1481
            }

            if (update.SmServiceAccountsChanged)
            {
                await _paymentService.AdjustServiceAccountsAsync(update.Organization, update.Plan,
                    update.SmServiceAccountsExcludingBase);

                // TODO: call ReferenceEventService - see AC-1481
            }
        }

        var organization = update.Organization;
        organization.SmSeats = update.SmSeats;
        organization.SmServiceAccounts = update.SmServiceAccounts;
        organization.MaxAutoscaleSmSeats = update.MaxAutoscaleSmSeats;
        organization.MaxAutoscaleSmServiceAccounts = update.MaxAutoscaleSmServiceAccounts;

        await _replaceOrganizationAndUpdateCacheCommand.RunAsync(organization);
    }

    private async Task SendSeatLimitEmailAsync(Organization organization)
    {
        try
        {
            var ownerEmails = (await _organizationUserRepository.GetManyByMinimumRoleAsync(organization.Id,
                    OrganizationUserType.Owner))
                .Select(u => u.Email).Distinct();

            await _mailService.SendSecretsManagerMaxSeatLimitReachedEmailAsync(organization, organization.MaxAutoscaleSmSeats!.Value, ownerEmails);

        }
        catch (Exception e)
        {
            _logger.LogError(e, $"Error encountered notifying organization owners of seats limit reached.");
        }
    }

    private async Task SendServiceAccountLimitEmailAsync(Organization organization)
    {
        try
        {
            var ownerEmails = (await _organizationUserRepository.GetManyByMinimumRoleAsync(organization.Id,
                    OrganizationUserType.Owner))
                .Select(u => u.Email).Distinct();

            await _mailService.SendSecretsManagerMaxServiceAccountLimitReachedEmailAsync(organization, organization.MaxAutoscaleSmServiceAccounts!.Value, ownerEmails);

        }
        catch (Exception e)
        {
            _logger.LogError(e, $"Error encountered notifying organization owners of machine accounts limit reached.");
        }

    }

    public async Task ValidateUpdateAsync(SecretsManagerSubscriptionUpdate update)
    {
        if (_globalSettings.SelfHosted)
        {
            var message = update.Autoscaling
                ? "Cannot autoscale on a self-hosted instance."
                : "Cannot update subscription on a self-hosted instance.";
            throw new BadRequestException(message);
        }

        ValidateOrganization(update);

        if (update.SmSeatsChanged)
        {
            await ValidateSmSeatsUpdateAsync(update);
        }

        if (update.SmServiceAccountsChanged)
        {
            await ValidateSmServiceAccountsUpdateAsync(update);
        }

        if (update.MaxAutoscaleSmSeatsChanged)
        {
            ValidateMaxAutoscaleSmSeatsUpdateAsync(update);
        }

        if (update.MaxAutoscaleSmServiceAccountsChanged)
        {
            ValidateMaxAutoscaleSmServiceAccountUpdate(update);
        }
    }

    private void ValidateOrganization(SecretsManagerSubscriptionUpdate update)
    {
        var organization = update.Organization;

        if (!organization.UseSecretsManager)
        {
            throw new BadRequestException("Organization has no access to Secrets Manager.");
        }

        if (update.Plan.ProductTier == ProductTierType.Free)
        {
            // No need to check the organization is set up with Stripe
            return;
        }

        if (string.IsNullOrWhiteSpace(organization.GatewayCustomerId))
        {
            throw new BadRequestException("No payment method found.");
        }

        if (string.IsNullOrWhiteSpace(organization.GatewaySubscriptionId))
        {
            throw new BadRequestException("No subscription found.");
        }
    }

    private async Task ValidateSmSeatsUpdateAsync(SecretsManagerSubscriptionUpdate update)
    {
        var organization = update.Organization;
        var plan = update.Plan;

        // Check if the organization has unlimited seats
        if (organization.SmSeats == null)
        {
            throw new BadRequestException("Organization has no Secrets Manager seat limit, no need to adjust seats");
        }

        if (update.Autoscaling && update.SmSeats!.Value < organization.SmSeats.Value)
        {
            throw new BadRequestException("Cannot use autoscaling to subtract seats.");
        }

        // Check plan maximum seats
        if (!plan.SecretsManager.HasAdditionalSeatsOption ||
            (plan.SecretsManager.MaxAdditionalSeats.HasValue && update.SmSeatsExcludingBase > plan.SecretsManager.MaxAdditionalSeats.Value))
        {
            var planMaxSeats = plan.SecretsManager.BaseSeats + plan.SecretsManager.MaxAdditionalSeats.GetValueOrDefault();
            throw new BadRequestException($"You have reached the maximum number of Secrets Manager seats ({planMaxSeats}) for this plan.");
        }

        // Check autoscale maximum seats
        if (update.MaxAutoscaleSmSeats.HasValue && update.SmSeats!.Value > update.MaxAutoscaleSmSeats.Value)
        {
            var message = update.Autoscaling
                ? "Secrets Manager seat limit has been reached."
                : "Cannot set max seat autoscaling below seat count.";
            throw new BadRequestException(message);
        }

        // Check minimum seats included with plan
        if (plan.SecretsManager.BaseSeats > update.SmSeats!.Value)
        {
            throw new BadRequestException($"Plan has a minimum of {plan.SecretsManager.BaseSeats} Secrets Manager  seats.");
        }

        // Check minimum seats required by business logic
        if (update.SmSeats.Value <= 0)
        {
            throw new BadRequestException("You must have at least 1 Secrets Manager seat.");
        }

        // Check minimum seats currently in use by the organization
        if (organization.SmSeats.Value > update.SmSeats.Value)
        {
            // Retrieve the number of currently occupied Secrets Manager seats for the organization.
            var occupiedSeats = await _organizationUserRepository.GetOccupiedSmSeatCountByOrganizationIdAsync(organization.Id);

            // Check if the occupied number of seats exceeds the updated seat count.
            // If so, throw an exception indicating that the subscription cannot be decreased below the current usage.
            if (occupiedSeats > update.SmSeats.Value)
            {
                throw new BadRequestException($"{occupiedSeats} users are currently occupying Secrets Manager seats. " +
                                              "You cannot decrease your subscription below your current occupied seat count.");
            }
        }

        // Check that SM seats aren't greater than password manager seats
        if (organization.Seats < update.SmSeats.Value)
        {
            throw new BadRequestException("You cannot have more Secrets Manager seats than Password Manager seats.");
        }
    }

    private async Task ValidateSmServiceAccountsUpdateAsync(SecretsManagerSubscriptionUpdate update)
    {
        var organization = update.Organization;
        var plan = update.Plan;

        // Check if the organization has unlimited service accounts
        if (organization.SmServiceAccounts == null)
        {
            throw new BadRequestException("Organization has no machine accounts limit, no need to adjust machine accounts");
        }

        if (update.Autoscaling && update.SmServiceAccounts!.Value < organization.SmServiceAccounts.Value)
        {
            throw new BadRequestException("Cannot use autoscaling to subtract machine accounts.");
        }

        // Check plan maximum service accounts
        if (!plan.SecretsManager.HasAdditionalServiceAccountOption ||
            (plan.SecretsManager.MaxAdditionalServiceAccount.HasValue && update.SmServiceAccountsExcludingBase > plan.SecretsManager.MaxAdditionalServiceAccount.Value))
        {
            var planMaxServiceAccounts = plan.SecretsManager.BaseServiceAccount +
                                         plan.SecretsManager.MaxAdditionalServiceAccount.GetValueOrDefault();
            throw new BadRequestException($"You have reached the maximum number of machine accounts ({planMaxServiceAccounts}) for this plan.");
        }

        // Check autoscale maximum service accounts
        if (update.MaxAutoscaleSmServiceAccounts.HasValue &&
            update.SmServiceAccounts!.Value > update.MaxAutoscaleSmServiceAccounts.Value)
        {
            var message = update.Autoscaling
                ? "Secrets Manager machine account limit has been reached."
                : "Cannot set max machine accounts autoscaling below machine account amount.";
            throw new BadRequestException(message);
        }

        // Check minimum service accounts included with plan
        if (plan.SecretsManager.BaseServiceAccount > update.SmServiceAccounts!.Value)
        {
            throw new BadRequestException($"Plan has a minimum of {plan.SecretsManager.BaseServiceAccount} machine accounts.");
        }

        // Check minimum service accounts required by business logic
        if (update.SmServiceAccounts.Value <= 0)
        {
            throw new BadRequestException("You must have at least 1 machine account.");
        }

        // Check minimum service accounts currently in use by the organization
        if (!organization.SmServiceAccounts.HasValue || organization.SmServiceAccounts.Value > update.SmServiceAccounts.Value)
        {
            var currentServiceAccounts = await _serviceAccountRepository.GetServiceAccountCountByOrganizationIdAsync(organization.Id);
            if (currentServiceAccounts > update.SmServiceAccounts)
            {
                throw new BadRequestException($"Your organization currently has {currentServiceAccounts} machine accounts. " +
                                              $"You cannot decrease your subscription below your current machine account usage.");
            }
        }
    }

    private void ValidateMaxAutoscaleSmSeatsUpdateAsync(SecretsManagerSubscriptionUpdate update)
    {
        var plan = update.Plan;

        if (!update.MaxAutoscaleSmSeats.HasValue)
        {
            // autoscale limit has been turned off, no validation required
            return;
        }

        if (update.SmSeats.HasValue && update.MaxAutoscaleSmSeats.Value < update.SmSeats.Value)
        {
            throw new BadRequestException($"Cannot set max Secrets Manager seat autoscaling below current Secrets Manager seat count.");
        }

        if (plan.SecretsManager.MaxSeats.HasValue && plan.SecretsManager.MaxSeats.Value > 0 && update.MaxAutoscaleSmSeats.Value > plan.SecretsManager.MaxSeats)
        {
            throw new BadRequestException(string.Concat(
                $"Your plan has a Secrets Manager seat limit of {plan.SecretsManager.MaxSeats}, ",
                $"but you have specified a max autoscale count of {update.MaxAutoscaleSmSeats}.",
                "Reduce your max autoscale count."));
        }

        if (!plan.SecretsManager.AllowSeatAutoscale)
        {
            throw new BadRequestException("Your plan does not allow Secrets Manager seat autoscaling.");
        }
    }

    private void ValidateMaxAutoscaleSmServiceAccountUpdate(SecretsManagerSubscriptionUpdate update)
    {
        var plan = update.Plan;

        if (!update.MaxAutoscaleSmServiceAccounts.HasValue)
        {
            // autoscale limit has been turned off, no validation required
            return;
        }

        if (update.SmServiceAccounts.HasValue && update.MaxAutoscaleSmServiceAccounts.Value < update.SmServiceAccounts.Value)
        {
            throw new BadRequestException(
                $"Cannot set max machine accounts autoscaling below current machine accounts count.");
        }

        if (!plan.SecretsManager.AllowServiceAccountsAutoscale)
        {
            throw new BadRequestException("Your plan does not allow machine accounts autoscaling.");
        }

        if (plan.SecretsManager.MaxServiceAccounts.HasValue && update.MaxAutoscaleSmServiceAccounts.Value > plan.SecretsManager.MaxServiceAccounts)
        {
            throw new BadRequestException(string.Concat(
                $"Your plan has a machine account limit of {plan.SecretsManager.MaxServiceAccounts}, ",
                $"but you have specified a max autoscale count of {update.MaxAutoscaleSmServiceAccounts}.",
                "Reduce your max autoscale count."));
        }
    }

    private async Task ValidateAutoScaleLimitsAsync(SecretsManagerSubscriptionUpdate update)
    {
        var (smSeatAutoScaleLimitReached, smServiceAccountsLimitReached) = await AreAutoscaleLimitsReachedAsync(update);

        if (smSeatAutoScaleLimitReached)
        {
            await SendSeatLimitEmailAsync(update.Organization);
        }

        if (smServiceAccountsLimitReached)
        {
            await SendServiceAccountLimitEmailAsync(update.Organization);
        }
    }

    private async Task<(bool, bool)> AreAutoscaleLimitsReachedAsync(SecretsManagerSubscriptionUpdate update)
    {
        var smSeatAutoScaleLimitReached = false;
        var smServiceAccountsLimitReached = false;

        var (occupiedSmSeats, occupiedSmServiceAccounts) = await GetOccupiedSmSeatsAndServiceAccountsAsync(update.Organization.Id);

        if (occupiedSmSeats > 0
            && update.MaxAutoscaleSmSeats is not null
            && occupiedSmSeats == update.MaxAutoscaleSmSeats!.Value)
        {
            smSeatAutoScaleLimitReached = true;
        }

        if (occupiedSmServiceAccounts > 0
            && update.MaxAutoscaleSmServiceAccounts is not null
            && occupiedSmServiceAccounts == update.MaxAutoscaleSmServiceAccounts!.Value)
        {
            smServiceAccountsLimitReached = true;
        }

        return (smSeatAutoScaleLimitReached, smServiceAccountsLimitReached);
    }

    /// <summary>
    /// Requests the number of Secret Manager seats and service accounts currently used by the organization
    /// </summary>
    /// <param name="organizationId"> The id of the organization</param>
    /// <returns > A tuple containing the occupied seats and the occupied service account counts</returns>
    private async Task<(int, int)> GetOccupiedSmSeatsAndServiceAccountsAsync(Guid organizationId)
    {
        var occupiedSmSeatsTask = _organizationUserRepository.GetOccupiedSmSeatCountByOrganizationIdAsync(organizationId);
        var occupiedServiceAccountsTask = _serviceAccountRepository.GetServiceAccountCountByOrganizationIdAsync(organizationId);
        return (await occupiedSmSeatsTask, await occupiedServiceAccountsTask);
    }
}
