using Bit.Core.AdminConsole.Entities;
using Bit.Core.Billing.Services;
using Bit.Core.Billing.Subscriptions.Schedules.Enums;
using Bit.Core.Models.Business;
using Bitwarden.Server.Sdk.Features;
using Stripe;
using static Bit.Core.Billing.Constants.StripeConstants;

namespace Bit.Core.Billing.Subscriptions.Schedules;

/// <summary>
/// Decides whether an organization's self-serve subscription changes are blocked because its Stripe subscription
/// has a schedule created by hand in the Stripe Dashboard, or because cancel recorded releasing one. Every path
/// that changes an organization subscription asks this query, so the rule lives in one place.
/// </summary>
public interface ISelfServeBlockedQuery
{
    /// <summary>
    /// Whether self-serve changes to <paramref name="subscription"/> are blocked. Returns false without classifying
    /// the schedule when the feature flag is off. When the flag is on, the subscription must have been loaded with
    /// <c>schedule</c> expanded if it has a schedule.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The feature flag is on and the subscription has a schedule that was not expanded.
    /// </exception>
    bool Run(Subscription subscription);

    /// <summary>
    /// Whether self-serve changes to <paramref name="subscription"/> are blocked. Use this when the caller listed
    /// the active schedule instead of expanding it onto the subscription.
    /// </summary>
    /// <param name="subscription">The subscription.</param>
    /// <param name="activeSchedule">The subscription's active schedule, or null when it has none.</param>
    bool Run(Subscription subscription, SubscriptionSchedule? activeSchedule);

    /// <summary>
    /// Whether self-serve changes are blocked for a subscription read through the payment service. A null
    /// subscription is not blocked. A <see cref="SubscriptionInfo.BillingSubscription.ScheduleOwnership"/> of null
    /// (the schedule could not be classified) counts as not blocked unless the released-schedule metadata is set;
    /// callers that must fail closed check for null themselves.
    /// </summary>
    bool Run(SubscriptionInfo.BillingSubscription? subscription);

    /// <summary>
    /// Whether self-serve changes to <paramref name="organization"/> are blocked, for paths that do not already
    /// load its Stripe subscription. Returns false without calling Stripe when the feature flag is off or the
    /// organization has no gateway subscription. Otherwise fetches the subscription with <c>schedule</c> expanded.
    /// Stripe failures propagate so the caller fails closed.
    /// </summary>
    Task<bool> RunAsync(Organization organization);
}

public class SelfServeBlockedQuery(
    IFeatureService featureService,
    IStripeAdapter stripeAdapter) : ISelfServeBlockedQuery
{
    public const string ErrorMessage =
        "You cannot manage your subscription because an update has already been scheduled. To make further changes, contact support.";

    public bool Run(Subscription subscription)
    {
        if (!IsFlagEnabled())
        {
            return false;
        }

        var ownership = SubscriptionScheduleOwnershipMapper.Map(subscription);

        if (ownership == SubscriptionScheduleOwnership.Unexpanded)
        {
            throw new InvalidOperationException(
                $"Subscription '{subscription.Id}' has a schedule that was not expanded.");
        }

        return IsBlocked(ownership, subscription.Metadata?.GetValueOrDefault(MetadataKeys.ReleasedManualScheduleId));
    }

    public bool Run(Subscription subscription, SubscriptionSchedule? activeSchedule)
    {
        if (!IsFlagEnabled())
        {
            return false;
        }

        var ownership = activeSchedule == null
            ? SubscriptionScheduleOwnership.None
            : SubscriptionScheduleOwnershipMapper.MapSchedule(activeSchedule);

        return IsBlocked(ownership, subscription.Metadata?.GetValueOrDefault(MetadataKeys.ReleasedManualScheduleId));
    }

    public bool Run(SubscriptionInfo.BillingSubscription? subscription) =>
        subscription != null &&
        IsFlagEnabled() &&
        IsBlocked(subscription.ScheduleOwnership ?? SubscriptionScheduleOwnership.None, subscription.ReleasedManualScheduleId);

    public async Task<bool> RunAsync(Organization organization)
    {
        if (!IsFlagEnabled() ||
            string.IsNullOrEmpty(organization.GatewaySubscriptionId))
        {
            return false;
        }

        var subscription = await stripeAdapter.GetSubscriptionAsync(
            organization.GatewaySubscriptionId,
            new SubscriptionGetOptions { Expand = ["schedule"] });

        return Run(subscription);
    }

    private bool IsFlagEnabled() =>
        featureService.IsEnabled(FeatureFlagKeys.PM41286_BlockSelfServeOnManualSchedules);

    // Callers check the flag first; this holds the only classification rule.
    private static bool IsBlocked(SubscriptionScheduleOwnership ownership, string? releasedManualScheduleId) =>
        ownership is SubscriptionScheduleOwnership.Foreign or SubscriptionScheduleOwnership.Unrecognized ||
        !string.IsNullOrEmpty(releasedManualScheduleId);
}
