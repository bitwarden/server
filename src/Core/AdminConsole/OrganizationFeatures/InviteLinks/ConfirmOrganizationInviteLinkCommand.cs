using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.OrganizationFeatures.InviteLinks.Interfaces;
using Bit.Core.AdminConsole.OrganizationFeatures.OrganizationUsers.UpdateUserResetPasswordEnrollment;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies;
using Bit.Core.AdminConsole.OrganizationFeatures.Policies.PolicyRequirements;
using Bit.Core.AdminConsole.Utilities;
using Bit.Core.AdminConsole.Utilities.v2.Results;
using Bit.Core.Auth.UserFeatures.EmergencyAccess.Interfaces;
using Bit.Core.Billing.Organizations;
using Bit.Core.Billing.Organizations.Commands;
using Bit.Core.Billing.Organizations.Models;
using Bit.Core.Billing.Services;
using Bit.Core.Entities;
using Bit.Core.Enums;
using Bit.Core.Exceptions;
using Bit.Core.Platform.Push;
using Bit.Core.Repositories;
using Bit.Core.Services;
using Microsoft.Extensions.Logging;
using None = OneOf.Types.None;

namespace Bit.Core.AdminConsole.OrganizationFeatures.InviteLinks;

/// <summary>
/// Confirms a user into an organization via an invite link. See
/// <see cref="IConfirmOrganizationInviteLinkCommand"/> for the behavior.
/// </summary>
/// <remarks>
/// Eligibility is delegated to <see cref="IConfirmOrganizationInviteLinkValidator"/>, which performs the
/// read-only prechecks, including all policy checks. This command owns the write side effects: removing the
/// user's emergency access when the Automatic User Confirmation policy applies, creating the membership when
/// needed, confirming it with the organization key, and running the policy-driven follow-ups.
/// </remarks>
public class ConfirmOrganizationInviteLinkCommand(
    IConfirmOrganizationInviteLinkValidator confirmOrganizationInviteLinkValidator,
    IOrganizationRepository organizationRepository,
    IOrganizationUserRepository organizationUserRepository,
    ICollectionRepository collectionRepository,
    IPolicyRequirementQuery policyRequirementQuery,
    IOrganizationService organizationService,
    IStripePaymentService stripePaymentService,
    IUpdateUserResetPasswordEnrollmentCommand updateUserResetPasswordEnrollmentCommand,
    IDeleteEmergencyAccessCommand deleteEmergencyAccessCommand,
    IPushNotificationService pushNotificationService,
    IReservePrivilegedControlsSeatsCommand reservePrivilegedControlsSeatsCommand,
    ISendPrivilegedControlsSeatNeededEmailCommand sendPrivilegedControlsSeatNeededEmailCommand,
    IEventService eventService,
    ILogger<ConfirmOrganizationInviteLinkCommand> logger)
    : IConfirmOrganizationInviteLinkCommand
{
    public async Task<Result<InviteLinkValidationError>> ConfirmAsync(ConfirmOrganizationInviteLinkRequest request)
    {
        var user = request.User;

        var validationResult = await confirmOrganizationInviteLinkValidator.ValidateAsync(
            new ConfirmOrganizationInviteLinkValidationRequest
            {
                OrganizationId = request.OrganizationId,
                Code = request.Code,
                User = user,
                ResetPasswordKey = request.ResetPasswordKey,
            });
        if (validationResult.IsError)
        {
            return validationResult.AsError;
        }

        // Checked before the membership is written, so a rejected enrollment leaves nothing written
        if (validationResult.AsSuccess.AccountRecoveryAutoEnrollEnabled &&
            request.ResetPasswordKeyContainedKeyId is not null)
        {
            var currentUserKeyId = user.GetUserKeyId();
            if (currentUserKeyId is not null && !currentUserKeyId.Equals(request.ResetPasswordKeyContainedKeyId))
            {
                return new ResetPasswordKeyUserKeyNotCurrentError();
            }
        }

        var membershipResult = await AddUserToOrganizationAsync(request, validationResult.AsSuccess, user);
        if (membershipResult.IsError)
        {
            return membershipResult.AsError;
        }

        await PerformPostConfirmSideEffectsAsync(request, validationResult.AsSuccess, membershipResult.AsSuccess);

        return new None();
    }

    private async Task PerformPostConfirmSideEffectsAsync(
        ConfirmOrganizationInviteLinkRequest request,
        ConfirmOrganizationInviteLinkValidationResult validationResult,
        OrganizationUser organizationUser)
    {
        var user = request.User;
        var organization = validationResult.Organization;

        await eventService.LogOrganizationUserEventAsync(organizationUser, EventType.OrganizationUser_InviteLinkConfirmed);

        await CreateDefaultCollectionAsync(organization, organizationUser, request.DefaultUserCollectionName);

        if (validationResult.AccountRecoveryAutoEnrollEnabled)
        {
            await updateUserResetPasswordEnrollmentCommand.UpdateUserResetPasswordEnrollmentAsync(
                organization.Id, user.Id, request.ResetPasswordKey, request.ResetPasswordKeyContainedKeyId, user.Id);
        }

        // The membership now carries the organization key, so notify the user's other devices to sync it.
        await pushNotificationService.PushSyncOrgKeysAsync(user.Id);
    }

    private async Task<Result<OrganizationUser, InviteLinkValidationError>> AddUserToOrganizationAsync(ConfirmOrganizationInviteLinkRequest request,
        ConfirmOrganizationInviteLinkValidationResult validationResult, User user)
    {
        var organization = validationResult.Organization;
        var existingOrganizationUser = validationResult.ExistingOrganizationUser;
        var autoConfirmPolicyEnabled = validationResult.AutoConfirmPolicyEnabled;

        if (existingOrganizationUser is not null)
        {
            return await ConfirmExistingMembershipAsync(organization, existingOrganizationUser, user, request.OrgUserKey,
                autoConfirmPolicyEnabled);
        }

        return await CreateConfirmedMembershipAsync(organization, user, request.OrgUserKey, autoConfirmPolicyEnabled);
    }

    /// <summary>
    /// The Automatic User Confirmation policy forbids emergency access for members, so the user's grants are
    /// removed before the membership is written. Doing it first means a failed delete never leaves a confirmed
    /// member who still holds emergency access.
    /// </summary>
    private async Task RemoveEmergencyAccessIfRequiredAsync(User user, bool autoConfirmPolicyEnabled)
    {
        if (autoConfirmPolicyEnabled)
        {
            await deleteEmergencyAccessCommand.DeleteAllByUserIdAsync(user.Id);
        }
    }

    /// <summary>
    /// Confirms an existing membership (a pending email invitation, a Staged provisioning row, or an accepted
    /// membership) by linking it to the user, releasing the org key, and moving it straight to
    /// <see cref="OrganizationUserStatusType.Confirmed"/>. A Staged row does not occupy a seat, so seats are
    /// expanded first when needed. Persisting via <c>ReplaceAsync</c> bumps the user's account revision date
    /// so their other devices sync.
    /// </summary>
    private async Task<Result<OrganizationUser, InviteLinkValidationError>> ConfirmExistingMembershipAsync(
        Organization organization, OrganizationUser existingOrganizationUser, User user, string orgUserKey,
        bool autoConfirmPolicyEnabled)
    {
        PrivilegedControlsSeatReservationResult? privilegedControlsSeatReservation = null;
        if (existingOrganizationUser.Status == OrganizationUserStatusType.Staged)
        {
            var seatReservationError = await ReserveSeatAsync(organization);
            if (seatReservationError is not null)
            {
                return seatReservationError;
            }

            if (existingOrganizationUser.AccessPam)
            {
                privilegedControlsSeatReservation = await reservePrivilegedControlsSeatsCommand.RunAsync(organization, 1);
                if (!privilegedControlsSeatReservation.Success)
                {
                    existingOrganizationUser.AccessPam = false;
                }
            }
        }

        var memberEmail = existingOrganizationUser.Email ?? user.Email;
        if (existingOrganizationUser.Status == OrganizationUserStatusType.Staged)
        {
            existingOrganizationUser.Invite();
        }

        if (existingOrganizationUser.Status == OrganizationUserStatusType.Invited)
        {
            existingOrganizationUser.Accept(user.Id);
        }

        existingOrganizationUser.Confirm(orgUserKey);

        await RemoveEmergencyAccessIfRequiredAsync(user, autoConfirmPolicyEnabled);

        await organizationUserRepository.ReplaceAsync(existingOrganizationUser);

        if (privilegedControlsSeatReservation?.Error is PrivilegedControlsSeatLimitReachedError)
        {
            await sendPrivilegedControlsSeatNeededEmailCommand.RunAsync(organization, memberEmail);
        }

        return existingOrganizationUser;
    }

    /// <summary>
    /// Creates a new membership for the user directly in <see cref="OrganizationUserStatusType.Confirmed"/>
    /// status with the org key, expanding the organization's seats first so a billing or persistence failure
    /// leaves no orphaned seat.
    /// </summary>
    private async Task<Result<OrganizationUser, InviteLinkValidationError>> CreateConfirmedMembershipAsync(
        Organization organization, User user, string orgUserKey, bool autoConfirmPolicyEnabled)
    {
        var seatReservationError = await ReserveSeatAsync(organization);
        if (seatReservationError is not null)
        {
            return seatReservationError;
        }

        var accessSecretsManager = await stripePaymentService.HasSecretsManagerStandalone(organization);
        var organizationUser = OrganizationUser.CreateConfirmed(organization.Id, user.Id, orgUserKey,
            OrganizationUserType.User);
        organizationUser.AccessSecretsManager = accessSecretsManager;

        await RemoveEmergencyAccessIfRequiredAsync(user, autoConfirmPolicyEnabled);

        await organizationUserRepository.CreateAsync(organizationUser);

        return organizationUser;
    }

    /// <summary>
    /// Reserves capacity for one more seat-occupying member. Runs before the membership is written so that a
    /// billing or persistence failure leaves no orphaned seat. Seat availability is checked here rather than in the
    /// validator so it is as close as possible to the write.
    /// </summary>
    private async Task<InviteLinkValidationError?> ReserveSeatAsync(Organization organization)
    {
        var occupiedSeatCount = (await organizationRepository.GetOccupiedSeatCountByOrganizationIdAsync(organization.Id)).Total;
        if (!OrganizationSeatAvailability.HasAvailableSeats(organization, occupiedSeatCount))
        {
            return new OrganizationHasNoAvailableSeatsError(organization.DisplayName());
        }

        return await TryExpandSeatsAsync(organization, occupiedSeatCount);
    }

    /// <summary>
    /// Only auto-adds when the organization is already at capacity.
    /// </summary>
    private async Task<InviteLinkValidationError?> TryExpandSeatsAsync(Organization organization, int occupiedSeatCount)
    {
        if (!organization.Seats.HasValue || occupiedSeatCount < organization.Seats.Value)
        {
            return null;
        }

        try
        {
            await organizationService.AutoAddSeatsAsync(organization, 1);
            return null;
        }
        catch (Exception ex) when (ex is BadRequestException or GatewayException)
        {
            // Known business failures (no payment method, autoscale cap, etc.) map to a 400.
            // Infrastructure failures propagate so they surface as 5xx with a correlation id.
            logger.LogWarning(ex, "Could not auto-add seat while confirming invite link for organization {OrganizationId}", organization.Id);
            return new SeatAddFailedError();
        }
    }

    /// <summary>
    /// Creates the user's default collection when the Organization Data Ownership policy applies. Failures
    /// are logged but not surfaced: the user is already confirmed and the collection can be recreated.
    /// </summary>
    private async Task CreateDefaultCollectionAsync(Organization organization, OrganizationUser organizationUser, string defaultUserCollectionName)
    {
        try
        {
            if (!await ShouldCreateDefaultCollectionAsync(organization, organizationUser, defaultUserCollectionName))
            {
                return;
            }

            await collectionRepository.CreateDefaultCollectionsAsync(
                organization.Id,
                [organizationUser.Id],
                defaultUserCollectionName);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to create default collection for user confirmed via invite link.");
        }
    }

    private async Task<bool> ShouldCreateDefaultCollectionAsync(Organization organization, OrganizationUser organizationUser, string defaultUserCollectionName) =>
        !string.IsNullOrWhiteSpace(defaultUserCollectionName)
        && organization.UseMyItems
        && (await policyRequirementQuery.GetAsync<OrganizationDataOwnershipPolicyRequirement>(organizationUser.UserId!.Value))
            .GetDefaultCollectionRequestOnConfirm(organization.Id).ShouldCreateDefaultCollection;
}
