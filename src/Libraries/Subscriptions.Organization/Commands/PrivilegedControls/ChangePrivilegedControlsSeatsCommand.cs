using Bit.Core.AdminConsole.OrganizationFeatures.Organizations.Interfaces;
using Bit.Core.Billing.Extensions;
using Bit.Core.Billing.Organizations;
using Bit.Core.Billing.Organizations.Commands;
using Bit.Core.Billing.Organizations.Helpers;
using Bit.Core.Billing.Subscriptions.Schedules;
using Bit.Core.Exceptions;
using Bitwarden.Server.Sdk.Environment;
using OrganizationEntity = Bit.Core.AdminConsole.Entities.Organization;

namespace Bit.Subscriptions.Organization.Commands.PrivilegedControls;

internal interface IChangePrivilegedControlsSeatsCommand
{
    /// <summary>
    /// Sets an organization's Privileged Controls seat count and autoscale limit. The subscription is only
    /// updated, and prorated, when the seat count changes; a call that changes only the limit saves it without
    /// touching Stripe.
    /// </summary>
    /// <param name="organization">The organization that already has Privileged Controls.</param>
    /// <param name="seats">The total number of Privileged Controls seats being requested.</param>
    /// <param name="maxAutoscaleSeats">The most seats the organization can autoscale to, or null for no limit.</param>
    /// <exception cref="BadRequestException">Thrown when the change is invalid or rejected.</exception>
    /// <exception cref="ConflictException">Thrown when the organization's subscription is in a state that prevents the change.</exception>
    Task Run(OrganizationEntity organization, int seats, int? maxAutoscaleSeats);
}

internal sealed class ChangePrivilegedControlsSeatsCommand(
    IPrivilegedControlsSeatChangeSetFactory seatChangeSetFactory,
    IUpdateOrganizationSubscriptionCommand updateOrganizationSubscriptionCommand,
    IReplaceOrganizationAndUpdateCacheCommand replaceOrganizationAndUpdateCacheCommand,
    IBitwardenEnvironment environment,
    ISubscriptionChangesBlockedQuery subscriptionChangesBlockedQuery) : IChangePrivilegedControlsSeatsCommand
{
    public async Task Run(OrganizationEntity organization, int seats, int? maxAutoscaleSeats)
    {
        if (environment.SelfHosted)
        {
            throw new BadRequestException("Cannot update subscription on a self-hosted instance.");
        }

        // The organization needs the Privileged Controls entitlement and at least one seat. With no seats, the seat
        // change step would treat this as a first purchase and charge immediately.
        if (!organization.UsePam || organization.PamSeats.GetValueOrDefault() < 1)
        {
            throw new BadRequestException("Your organization doesn't have Privileged Controls.");
        }

        if (string.IsNullOrWhiteSpace(organization.GatewaySubscriptionId))
        {
            throw new BadRequestException("No subscription found.");
        }

        if (maxAutoscaleSeats < seats)
        {
            throw new BadRequestException("Cannot set max seat autoscaling below the Privileged Controls seat count.");
        }

        if (!BillingExtensions.PrivilegedControlsAutoscaleLimitFits(maxAutoscaleSeats, organization.MaxAutoscaleSeats))
        {
            throw new BadRequestException(
                "You cannot set a Privileged Controls autoscale limit higher than the Password Manager autoscale limit.");
        }

        await ThrowIfLimitOnlyChangeIsBlockedAsync(organization, seats, maxAutoscaleSeats);

        if (seats != organization.PamSeats)
        {
            var changeSet = await seatChangeSetFactory.CreateAsync(organization, seats);
            (await updateOrganizationSubscriptionCommand.Run(organization, changeSet)).GetValueOrThrowHttpException();
        }

        organization.PamSeats = seats;
        organization.MaxAutoscalePamSeats = maxAutoscaleSeats;
        await replaceOrganizationAndUpdateCacheCommand.RunAsync(organization);
    }

    /// <summary>
    /// Seat changes are checked when they update the Stripe subscription. A change to only the autoscale limit never
    /// calls Stripe, so it needs its own check.
    /// </summary>
    private async Task ThrowIfLimitOnlyChangeIsBlockedAsync(OrganizationEntity organization, int seats, int? maxAutoscaleSeats)
    {
        var limitOnlyChange = seats == organization.PamSeats && maxAutoscaleSeats != organization.MaxAutoscalePamSeats;

        if (limitOnlyChange && await subscriptionChangesBlockedQuery.Run(organization))
        {
            throw new BadRequestException(SubscriptionChangesBlockedErrors.Message);
        }
    }
}
