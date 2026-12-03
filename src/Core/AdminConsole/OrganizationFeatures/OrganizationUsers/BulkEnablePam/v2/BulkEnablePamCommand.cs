using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Utilities.v2.Results;
using Bit.Core.Billing.Organizations.Commands;
using Bit.Core.Billing.Organizations.Helpers;
using Bit.Core.Entities;
using Bit.Core.Repositories;
using OneOf.Types;

namespace Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.BulkEnablePam.v2;

public class BulkEnablePamCommand(
    IOrganizationUserRepository organizationUserRepository,
    IReservePrivilegedControlsSeatsCommand reservePrivilegedControlsSeatsCommand,
    IBulkEnablePamValidator validator) : IBulkEnablePamCommand
{
    public async Task<CommandResult<ICollection<BulkCommandResult>>> BulkEnablePamAsync(BulkEnablePamRequest request)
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

    private static int CountSeatsRequested(IEnumerable<OrganizationUser> organizationUsers) =>
        organizationUsers.Count(organizationUser =>
            PrivilegedControlsSeatOccupancy.OccupiesSeat(organizationUser.Status));

    /// <summary>
    /// Reserves the seats the members need, then grants them access. Nothing is saved when the reservation fails.
    /// </summary>
    private async Task<CommandResult> GrantAsync(Organization organization, List<OrganizationUser> organizationUsers)
    {
        if (organizationUsers.Count == 0)
        {
            return new None();
        }

        var reservation = await reservePrivilegedControlsSeatsCommand.RunAsync(organization,
            CountSeatsRequested(organizationUsers));
        if (!reservation.Success)
        {
            return reservation.Error!;
        }

        foreach (var organizationUser in organizationUsers)
        {
            organizationUser.AccessPam = true;
        }

        await organizationUserRepository.ReplaceManyAsync(organizationUsers);
        return new None();
    }
}
