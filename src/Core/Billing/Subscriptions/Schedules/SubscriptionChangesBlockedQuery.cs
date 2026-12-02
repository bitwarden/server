using Bit.Core.AdminConsole.Entities;
using Bit.Core.Billing.Services;
using Bit.Core.Billing.Subscriptions.Schedules.Enums;
using Bitwarden.Server.Sdk.Features;
using Stripe;

namespace Bit.Core.Billing.Subscriptions.Schedules;

/// <summary>
/// Decides whether an organization's self-serve subscription changes are blocked because its Stripe subscription
/// has a schedule created by hand in the Stripe Dashboard.
/// </summary>
public interface ISubscriptionChangesBlockedQuery
{
    /// <summary>
    /// Whether self-serve changes to the organization's subscription are blocked. Returns false without calling
    /// Stripe when the feature flag is off.
    /// </summary>
    /// <param name="organization">The organization whose subscription is being changed.</param>
    /// <param name="subscription">
    /// The organization's subscription with <c>schedule</c> expanded, when the caller already fetched it. When null,
    /// the query fetches it.
    /// </param>
    /// <exception cref="InvalidOperationException">
    /// The subscription checked, whether passed in or fetched, has a schedule that was not expanded.
    /// </exception>
    Task<bool> Run(Organization organization, Subscription? subscription = null);
}

public class SubscriptionChangesBlockedQuery(
    IFeatureService featureService,
    IStripeAdapter stripeAdapter) : ISubscriptionChangesBlockedQuery
{
    public async Task<bool> Run(Organization organization, Subscription? subscription = null)
    {
        if (!featureService.IsEnabled(FeatureFlagKeys.PM41286_BlockSelfServeOnManualSchedules))
        {
            return false;
        }

        var resolvedSubscription = subscription ?? await GetSubscriptionAsync(organization);
        if (resolvedSubscription == null)
        {
            return false;
        }

        return SubscriptionScheduleOwnershipMapper.Map(resolvedSubscription) switch
        {
            SubscriptionScheduleOwnership.Foreign or SubscriptionScheduleOwnership.Unrecognized => true,
            SubscriptionScheduleOwnership.Unexpanded => throw new InvalidOperationException(
                $"Subscription '{resolvedSubscription.Id}' has a schedule that was not expanded."),
            _ => false
        };
    }

    /// <summary>
    /// Fetches the organization's subscription with <c>schedule</c> expanded, or returns null without calling Stripe
    /// when the organization has no Stripe subscription.
    /// </summary>
    private async Task<Subscription?> GetSubscriptionAsync(Organization organization)
    {
        if (string.IsNullOrEmpty(organization.GatewaySubscriptionId))
        {
            return null;
        }

        return await stripeAdapter.GetSubscriptionAsync(
            organization.GatewaySubscriptionId,
            new SubscriptionGetOptions { Expand = ["schedule"] });
    }
}
