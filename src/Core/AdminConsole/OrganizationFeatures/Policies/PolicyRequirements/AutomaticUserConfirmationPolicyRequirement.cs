using Bit.Core.AdminConsole.Enums;
using Bit.Core.AdminConsole.Models.Data.Organizations.Policies;
using Bit.Core.Enums;

namespace Bit.Core.AdminConsole.OrganizationFeatures.Policies.PolicyRequirements;

/// <summary>
/// Represents the enforcement status of the Automatic User Confirmation policy.
/// </summary>
/// <remarks>
/// The Automatic User Confirmation policy is enforced against all types of users regardless of status or type.
///
/// Accepted, Confirmed, and Revoked users cannot:
/// <ul>
/// <li>Be a member of another organization (similar to Single Organization Policy)</li>
/// <li>Cannot be a provider</li>
/// </ul>
/// </remarks>
/// <param name="policyDetails">Collection of policy details that apply to this user id</param>
public class AutomaticUserConfirmationPolicyRequirement(IEnumerable<PolicyDetails> policyDetails) : IPolicyRequirement
{
    /// <summary>
    /// Returns true if the user cannot invite to emergency access because they are in an
    /// auto-confirm organization with status Accepted, Confirmed, or Revoked.
    /// </summary>
    public bool GrantorCannotInviteToEmergencyAccess() => policyDetails.Any(p =>
        p.OrganizationUserStatus is
            OrganizationUserStatusType.Accepted or
            OrganizationUserStatusType.Confirmed or
            OrganizationUserStatusType.Revoked);

    /// <summary>
    /// Returns true if the user cannot accept emergency access because they are in an
    /// auto-confirm organization with status Accepted, Confirmed, or Revoked.
    /// </summary>
    public bool GranteeCannotAcceptEmergencyAccess() => policyDetails.Any(p =>
        p.OrganizationUserStatus is
            OrganizationUserStatusType.Accepted or
            OrganizationUserStatusType.Confirmed or
            OrganizationUserStatusType.Revoked);

    public bool CannotJoinProvider() => policyDetails.Any(IsMember);

    public bool CannotCreateProvider() => policyDetails.Any(IsMember);

    public bool CannotCreateNewOrganization() => policyDetails.Any(IsMember);

    public bool IsEnabled(Guid organizationId) => policyDetails.Any(p => p.OrganizationId == organizationId);

    public bool IsEnabledForOrganizationsOtherThan(Guid organizationId) =>
        policyDetails.Any(p => p.OrganizationId != organizationId && IsMember(p));

    // Invited users have not accepted yet. Revoked users are still members: policy details only
    // include revoked users who accepted before they were revoked, so they may already hold keys.
    private static bool IsMember(PolicyDetails policyDetails) =>
        policyDetails.HasStatus([
            OrganizationUserStatusType.Accepted,
            OrganizationUserStatusType.Confirmed,
            OrganizationUserStatusType.Revoked
        ]);
}

public class AutomaticUserConfirmationPolicyRequirementFactory : BasePolicyRequirementFactory<AutomaticUserConfirmationPolicyRequirement>
{
    public override PolicyType PolicyType => PolicyType.AutomaticUserConfirmation;

    protected override IEnumerable<OrganizationUserType> ExemptRoles => [];

    protected override IEnumerable<OrganizationUserStatusType> ExemptStatuses => [];

    protected override bool ExemptProviders => false;

    public override AutomaticUserConfirmationPolicyRequirement Create(IEnumerable<PolicyDetails> policyDetails) =>
        new(policyDetails);
}
