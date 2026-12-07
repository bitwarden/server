using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.Interfaces;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.UpdateUser.v2;
using Bit.Core.AdminConsole.Utilities.v2.Results;
using Bit.Core.Billing.Pricing;
using Bit.Core.Entities;
using Bit.Core.Models.Business;
using Bit.Core.OrganizationFeatures.OrganizationSubscriptions.Interface;
using Bit.Core.Repositories;
using Bit.Core.Settings;
using OneOf.Types;

namespace Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.BulkEnableSecretsManager;

public class BulkEnableSecretsManagerCommand(
    IOrganizationUserRepository organizationUserRepository,
    ICountNewSmSeatsRequiredQuery countNewSmSeatsRequiredQuery,
    IPricingClient pricingClient,
    IUpdateSecretsManagerSubscriptionCommand updateSecretsManagerSubscriptionCommand,
    IGlobalSettings globalSettings,
    IBulkEnableSecretsManagerValidator validator) : IBulkEnableSecretsManagerCommand
{
    public async Task<CommandResult<ICollection<BulkCommandResult>>> BulkEnableSecretsManagerAsync(
        BulkEnableSecretsManagerRequest request)
    {
        var validationResults = validator.Validate(request);

        var grantResult = await GrantAsync(request.Organization, [.. validationResults.Successes()]);

        return grantResult.Match<CommandResult<ICollection<BulkCommandResult>>>(
            error => error,
            _ => validationResults.Select(ToBulkCommandResult).ToList());
    }

    private static BulkCommandResult ToBulkCommandResult(BulkCommandResult<OrganizationUser> validationResult) =>
        new(validationResult.Id, validationResult.Result.Match<CommandResult>(
            error => error,
            _ => new None()));

    /// <summary>
    /// Adds the seats the members need, then grants them access. Nothing is saved when the seats can't be added.
    /// </summary>
    private async Task<CommandResult> GrantAsync(Organization organization, List<OrganizationUser> organizationUsers)
    {
        if (organizationUsers.Count == 0)
        {
            return new None();
        }

        var seatResult = await AddSeatsAsync(organization, organizationUsers.Count);
        if (seatResult.IsError)
        {
            return seatResult;
        }

        foreach (var organizationUser in organizationUsers)
        {
            organizationUser.AccessSecretsManager = true;
        }

        await organizationUserRepository.ReplaceManyAsync(organizationUsers);
        return new None();
    }

    /// <summary>
    /// Adds any Secrets Manager seats needed beyond those available, with a single subscription update. A failed
    /// update throws its <see cref="Bit.Core.Exceptions.BadRequestException"/>.
    /// </summary>
    private async Task<CommandResult> AddSeatsAsync(Organization organization, int seatsRequested)
    {
        var additionalSmSeatsRequired =
            await countNewSmSeatsRequiredQuery.CountNewSmSeatsRequiredAsync(organization.Id, seatsRequested);
        if (additionalSmSeatsRequired <= 0)
        {
            return new None();
        }

        // Self-hosted instances can't autoscale their Stripe subscription, so reject before touching billing.
        if (globalSettings.SelfHosted)
        {
            return new CannotAutoscaleSecretsManagerSeatsOnSelfHost();
        }

        var plan = await pricingClient.GetPlanOrThrow(organization.PlanType);
        var update = new SecretsManagerSubscriptionUpdate(organization, plan, true)
            .AdjustSeats(additionalSmSeatsRequired);
        await updateSecretsManagerSubscriptionCommand.UpdateSubscriptionAsync(update);
        return new None();
    }
}
