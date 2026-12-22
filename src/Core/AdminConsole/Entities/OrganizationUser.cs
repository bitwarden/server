using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using Bit.Core.AdminConsole.Entities;
using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.Interfaces;
using Bit.Core.AdminConsole.Models.Data;
using Bit.Core.Enums;
using Bit.Core.Models;
using Bit.Core.Models.Data;
using Bit.Core.Utilities;

namespace Bit.Core.Entities;

/// <summary>
/// An association table between one <see cref="User"/> and one <see cref="Organization"/>, representing that user's
/// membership in the organization. "Member" refers to the OrganizationUser object.
/// </summary>
public class OrganizationUser : ITableObject<Guid>, IExternal, IOrganizationUser, IOrganizationUserRole
{
    /// <summary>
    /// A unique random identifier.
    /// </summary>
    public Guid Id { get; set; }
    /// <summary>
    /// The ID of the Organization that the user is a member of.
    /// </summary>
    public Guid OrganizationId { get; set; }
    /// <summary>
    /// The ID of the User that is the member. This is NULL if the Status is Invited (or Invited and then Revoked), because
    /// it is not linked to a specific User yet.
    /// </summary>
    public Guid? UserId { get; set; }
    /// <summary>
    /// The email address of the user invited to the organization. This is NULL if the Status is not Invited (or
    /// Invited and then Revoked), because in that case the OrganizationUser is linked to a User
    /// and the email is stored on the User object.
    /// </summary>
    [MaxLength(256)]
    public string? Email { get; set; }
    /// <summary>
    /// The Organization symmetric key encrypted with the User's public key. NULL if the user is not in a Confirmed
    /// (or Confirmed and then Revoked) status.
    /// </summary>
    public string? Key { get; set; }
    /// <summary>
    /// The User's symmetric key encrypted with the Organization's public key. NULL if the OrganizationUser
    /// is not enrolled in account recovery.
    /// </summary>
    public string? ResetPasswordKey { get; set; }
    /// <summary>
    /// The hex-encoded key id of the user key that <see cref="ResetPasswordKey"/> contains. The organization's
    /// public key encrypts the user key, so the server cannot read this id from the ciphertext; the client supplies it.
    /// NULL if the id is not known.
    /// </summary>
    [MaxLength(32)]
    [KeyId]
    public string? ResetPasswordKeyContainedKeyId { get; set; }
    /// <summary>
    /// The V2 user key wrapped with the V1 user key, as JSON. Set during a V1 to V2 upgrade rotation.
    /// An Organization admin reaches the V1 user key through account recovery, so the admin can unwrap
    /// the V2 user key from this token and update <see cref="ResetPasswordKey"/> to it. NULL at all other times.
    /// </summary>
    public string? V2UpgradeToken { get; set; }
    /// <inheritdoc cref="OrganizationUserStatusType"/>
    public OrganizationUserStatusType Status { get; set; }
    /// <summary>
    /// Represents the different stages of a member's lifecycle in an organization.
    /// The <see cref="OrganizationUser"/> object is populated differently depending on their Status.
    /// </summary>
    /// <remarks>
    /// This is effectively a v2 version of OrganizationUserStatusType that severs Revoked as a status type.
    ///
    /// It is not fully in use yet and should not be used outside the restore/revoke flows.
    /// It is only used to back up the Status before revoking a user, and restore
    /// the user to the correct status later. It should be null if the user is not revoked.
    /// </remarks>
    public OrganizationUserStatusTypeNew? StatusNew { get; set; }
    /// <summary>
    /// The User's role in the Organization.
    /// </summary>
    public OrganizationUserType Type { get; set; }
    /// <summary>
    /// An ID used to identify the OrganizationUser with an external directory service. Used by Directory Connector
    /// and SCIM.
    /// </summary>
    [MaxLength(300)]
    public string? ExternalId { get; set; }
    /// <summary>
    /// The name used to identify the OrganizationUser in an external directory service, e.g. the SCIM userName.
    /// </summary>
    [MaxLength(300)]
    public string? ExternalName { get; set; }
    /// <summary>
    /// The date the OrganizationUser was created, i.e. when the User was first invited to the Organization.
    /// </summary>
    public DateTime CreationDate { get; internal set; } = DateTime.UtcNow;
    /// <summary>
    /// The last date the OrganizationUser entry was updated.
    /// </summary>
    public DateTime RevisionDate { get; set; } = DateTime.UtcNow;
    /// <summary>
    /// A json blob representing the <see cref="Bit.Core.Models.Data.Permissions"/> of the OrganizationUser if they
    /// are a Custom user role (i.e. the <see cref="OrganizationUserType"/> is Custom). MAY be NULL if they are not
    /// a custom user, but this is not guaranteed; do not use this to determine their role.
    /// </summary>
    /// <remarks>
    /// Avoid using this property directly - instead use the <see cref="GetPermissions"/> and <see cref="SetPermissions"/>
    /// helper methods.
    /// </remarks>
    public string? Permissions { get; set; }
    /// <summary>
    /// True if the User has access to Secrets Manager for this Organization, false otherwise.
    /// </summary>
    public bool AccessSecretsManager { get; set; }
    /// <summary>
    /// True if the User has access to Privileged Access Management for this Organization, false otherwise.
    /// </summary>
    public bool AccessPam { get; set; }
    /// <summary>
    /// The reason a user is revoked. Null if the user is not revoked, or was revoked before
    /// revocation reasons were tracked.
    /// </summary>
    public RevocationReason? RevocationReason { get; set; }
    /// <summary>
    /// When the next invite reminder is due. Null when no reminders are scheduled.
    /// A revoke keeps this value for a later restore.
    /// </summary>
    public DateTime? InviteReminderDueDate { get; set; }
    /// <summary>
    /// The number of invite reminders claimed in the current sequence. Null when no reminders are scheduled.
    /// </summary>
    public byte? InviteRemindersSentCount { get; set; }

    /// <summary>
    /// Clears the invite reminder schedule
    /// </summary>
    public void ClearInviteReminders()
    {
        InviteReminderDueDate = null;
        InviteRemindersSentCount = null;
    }

    /// <summary>
    /// Checks whether the given reset password key is non-null and non-whitespace.
    /// </summary>
    public static bool IsValidResetPasswordKey(string? resetPasswordKey)
        => !string.IsNullOrWhiteSpace(resetPasswordKey);

    /// <summary>
    /// Whether this organization user is enrolled in account recovery.
    /// </summary>
    public bool IsEnrolledInAccountRecovery() => IsValidResetPasswordKey(ResetPasswordKey);

    /// <summary>
    /// Resolves the status the user should return to when restored from Revoked. Prefers
    /// <see cref="StatusNew"/> when populated (set by revoke); otherwise falls back to inferring
    /// the prior status from the row's property arrangement, for rows revoked before that snapshot
    /// was being tracked.
    /// </summary>
    public OrganizationUserStatusType GetPriorActiveOrganizationUserStatusType()
    {
        if (StatusNew.HasValue)
        {
            return StatusNew.Value.ToOrganizationUserStatusType();
        }

        var status = OrganizationUserStatusType.Invited;
        if (UserId.HasValue && string.IsNullOrWhiteSpace(Email))
        {
            // Has UserId & Email is null, then Accepted
            status = OrganizationUserStatusType.Accepted;
            if (!string.IsNullOrWhiteSpace(Key))
            {
                // We have an org key for this user, user was confirmed
                status = OrganizationUserStatusType.Confirmed;
            }
        }

        return status;
    }

    public void SetNewId()
    {
        Id = CombGuid.Generate();
    }

    /// <summary>
    /// Creates an Invited member with <see cref="Email"/> set and <see cref="UserId"/>/<see cref="Key"/> null.
    /// Performs no validation (e.g. policies, seats); callers are responsible for that.
    /// </summary>
    /// <param name="creationDate">
    /// Stamped onto <see cref="CreationDate"/> and <see cref="RevisionDate"/>; defaults to the current UTC time.
    /// </param>
    public static OrganizationUser CreateInvited(Guid organizationId, string email, OrganizationUserType type,
        string? externalId = null, DateTimeOffset? creationDate = null)
        => Create(organizationId, OrganizationUserStatusType.Invited, type, externalId, email: email,
            creationDate: creationDate);

    /// <summary>
    /// Creates an Accepted member with <see cref="UserId"/> set and <see cref="Email"/>/<see cref="Key"/> null.
    /// Performs no validation (e.g. policies, seats); callers are responsible for that.
    /// </summary>
    public static OrganizationUser CreateAccepted(Guid organizationId, Guid userId, OrganizationUserType type,
        string? externalId = null)
        => Create(organizationId, OrganizationUserStatusType.Accepted, type, externalId, userId: userId);

    /// <summary>
    /// Creates a Confirmed member with <see cref="UserId"/>/<see cref="Key"/> set and <see cref="Email"/> null.
    /// Performs no validation (e.g. policies, seats); callers are responsible for that.
    /// </summary>
    public static OrganizationUser CreateConfirmed(Guid organizationId, Guid userId, string key,
        OrganizationUserType type, string? externalId = null, DateTimeOffset? creationDate = null)
        => Create(organizationId, OrganizationUserStatusType.Confirmed, type, externalId, userId: userId, key: key,
            creationDate: creationDate);

    /// <summary>
    /// Creates a Staged member with <see cref="Email"/>/<see cref="ExternalId"/> set and
    /// <see cref="UserId"/>/<see cref="Key"/> null.
    /// Performs no validation (e.g. policies, seats); callers are responsible for that.
    /// </summary>
    /// <param name="creationDate">
    /// Stamped onto <see cref="CreationDate"/> and <see cref="RevisionDate"/>; defaults to the current UTC time.
    /// </param>
    public static OrganizationUser CreateStaged(Guid organizationId, string email, string externalId,
        OrganizationUserType type, DateTimeOffset? creationDate = null)
        => Create(organizationId, OrganizationUserStatusType.Staged, type, externalId, email: email,
            creationDate: creationDate);

    private static OrganizationUser Create(Guid organizationId, OrganizationUserStatusType status,
        OrganizationUserType type, string? externalId, string? email = null, Guid? userId = null, string? key = null,
        DateTimeOffset? creationDate = null)
    {
        var date = creationDate?.UtcDateTime ?? DateTime.UtcNow;

        return new()
        {
            Id = CombGuid.Generate(),
            OrganizationId = organizationId,
            Status = status,
            Type = type,
            ExternalId = externalId,
            Email = email?.ToLowerInvariant(),
            UserId = userId,
            Key = key,
            CreationDate = date,
            RevisionDate = date,
        };
    }

    /// <summary>
    /// Moves a Staged member to Invited.
    /// Performs no validation (e.g. policies, seats); callers are responsible for that.
    /// </summary>
    /// <param name="revisionDate">Stamped onto <see cref="RevisionDate"/>; defaults to the current UTC time.</param>
    /// <exception cref="InvalidOperationException">The member is not Staged.</exception>
    public void Invite(DateTimeOffset? revisionDate = null)
    {
        EnsureStatus(OrganizationUserStatusType.Staged);

        Status = OrganizationUserStatusType.Invited;
        RevisionDate = revisionDate?.UtcDateTime ?? DateTime.UtcNow;
    }

    /// <summary>
    /// Moves an Invited member back to Staged. Only for undoing an <see cref="Invite"/> whose follow-up failed
    /// (e.g. the invite email was not sent); it is not a normal lifecycle step.
    /// Performs no validation; callers are responsible for restoring anything else they changed.
    /// </summary>
    /// <exception cref="InvalidOperationException">The member is not Invited.</exception>
    public void RevertInvite()
    {
        EnsureStatus(OrganizationUserStatusType.Invited);

        Status = OrganizationUserStatusType.Staged;
    }

    /// <summary>
    /// Moves an Invited member to Accepted and links it to <paramref name="userId"/>.
    /// Performs no validation (e.g. policies, seats); callers are responsible for that.
    /// </summary>
    /// <exception cref="InvalidOperationException">The member is not Invited.</exception>
    public void Accept(Guid userId)
    {
        EnsureStatus(OrganizationUserStatusType.Invited);

        Status = OrganizationUserStatusType.Accepted;
        UserId = userId;
        Email = null;
        ClearInviteReminders();
    }

    /// <summary>
    /// Moves an Accepted member to Confirmed with the encrypted organization <paramref name="key"/>.
    /// Performs no validation (e.g. policies, seats); callers are responsible for that.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="key"/> is null or whitespace.</exception>
    /// <exception cref="InvalidOperationException">The member is not Accepted.</exception>
    public void Confirm(string key, DateTimeOffset? revisionDate = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        EnsureStatus(OrganizationUserStatusType.Accepted);

        Status = OrganizationUserStatusType.Confirmed;
        Key = key;
        Email = null;
        RevisionDate = revisionDate?.UtcDateTime ?? DateTime.UtcNow;
    }

    /// <summary>
    /// Moves a member to Revoked, saving its current status in <see cref="StatusNew"/> for <see cref="Restore"/>.
    /// Performs no validation (e.g. last confirmed owner); callers are responsible for that.
    /// </summary>
    /// <exception cref="InvalidOperationException">The member is already Revoked.</exception>
    public void Revoke(RevocationReason reason)
    {
        if (Status == OrganizationUserStatusType.Revoked)
        {
            throw new InvalidOperationException(
                $"Cannot {nameof(Revoke)} an organization user that is already {OrganizationUserStatusType.Revoked}.");
        }

        StatusNew = Status.ToOrganizationUserStatusTypeNew();
        Status = OrganizationUserStatusType.Revoked;
        RevocationReason = reason;
    }

    /// <summary>
    /// Moves a Revoked member back to its prior status (see <see cref="GetPriorActiveOrganizationUserStatusType"/>).
    /// Performs no validation (e.g. policies, seats); callers are responsible for that.
    /// </summary>
    /// <exception cref="InvalidOperationException">The member is not Revoked.</exception>
    public void Restore()
    {
        EnsureStatus(OrganizationUserStatusType.Revoked);

        Status = GetPriorActiveOrganizationUserStatusType();
        StatusNew = null;
        RevocationReason = null;
    }

    private void EnsureStatus(OrganizationUserStatusType expected, [CallerMemberName] string transition = "")
    {
        if (Status != expected)
        {
            throw new InvalidOperationException(
                $"Cannot {transition} an organization user with status {Status}; expected {expected}.");
        }
    }

    public Permissions? GetPermissions()
    {
        return string.IsNullOrWhiteSpace(Permissions) ? null
            : CoreHelpers.LoadClassFromJsonData<Permissions>(Permissions);
    }

    public void SetPermissions(Permissions permissions)
    {
        Permissions = CoreHelpers.ClassToJsonData(permissions);
    }

    public OrganizationUser UpdateOrganizationUser(OrganizationUserType organizationUserType,
        Permissions? permissions,
        bool accessSecretsManager,
        bool accessPam,
        TimeProvider timeProvider)
    {
        if (organizationUserType != OrganizationUserType.Custom)
        {
            // Custom permissions only apply to the Custom role. Clear them so a member demoted from Custom doesn't
            // keep a stale permissions blob.
            Permissions = null;
        }
        else if (permissions is not null)
        {
            SetPermissions(permissions);
        }

        Type = organizationUserType;
        AccessSecretsManager = accessSecretsManager;
        AccessPam = accessPam;
        RevisionDate = timeProvider.GetUtcNow().UtcDateTime;
        return this;
    }
}
