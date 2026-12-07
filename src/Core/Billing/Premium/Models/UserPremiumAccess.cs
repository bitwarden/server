namespace Bit.Core.Billing.Premium.Models;

/// <summary>
/// Represents user premium access status from personal subscriptions and organization memberships.
/// </summary>
public class UserPremiumAccess
{
    /// <summary>
    /// The unique identifier for the user.
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// Indicates whether the user has a personal premium subscription.
    /// This does NOT include premium access from organizations.
    /// </summary>
    public bool PersonalPremium { get; set; }

    /// <summary>
    /// Indicates whether the user has premium access through any organization membership.
    /// This is true if the user is a member of at least one enabled organization that grants premium access to users.
    /// </summary>
    public bool OrganizationPremium { get; set; }

    /// <summary>
    /// When the user's reverse Premium trial ends, or null if the user is not in the trial group.
    /// This is stored data only: whether the trial currently grants access depends on the clock and a
    /// feature flag, which <see cref="Queries.IHasPremiumAccessQuery"/> applies.
    /// </summary>
    public DateTime? ReversePremiumTrialEndDate { get; set; }

    /// <summary>
    /// Indicates whether the user has premium access from a personal subscription or an organization.
    /// This does NOT include access from an active reverse Premium trial - use
    /// <see cref="Queries.IHasPremiumAccessQuery"/> to check whether the user can access premium features.
    /// </summary>
    public bool HasPremiumAccess => PersonalPremium || OrganizationPremium;
}
