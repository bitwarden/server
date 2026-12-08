// FIXME: Update this file to be null safe and then delete the line below
#nullable disable

using Bit.Api.AdminConsole.Models.Response;
using Bit.Api.Providers.Models.Response;
using Bit.Core.AdminConsole.Models.Data.Provider;
using Bit.Core.Entities;
using Bit.Core.KeyManagement.Models.Api.Response;
using Bit.Core.KeyManagement.Models.Data;
using Bit.Core.Models.Api;
using Bit.Core.Models.Data.Organizations.OrganizationUsers;

namespace Bit.Api.Models.Response;

public class ProfileResponseModel : ResponseModel
{
    public ProfileResponseModel(User user,
        UserAccountKeysData userAccountKeysData,
        IEnumerable<OrganizationUserOrganizationDetails> organizationsUserDetails,
        IEnumerable<ProviderUserProviderDetails> providerUserDetails,
        IEnumerable<ProviderUserOrganizationDetails> providerUserOrganizationDetails,
        bool twoFactorEnabled,
        bool premiumFromOrganization,
        IEnumerable<Guid> organizationIdsClaimingUser,
        IEnumerable<OrganizationUserOrganizationDetails> organizationsUserDetailsNew = null,
        bool reversePremiumTrialEnabled = false) : base("profile")
    {
        if (user == null)
        {
            throw new ArgumentNullException(nameof(user));
        }

        Id = user.Id;
        Name = user.Name;
        Email = user.Email;
        EmailVerified = user.EmailVerified;
        Premium = user.Premium;
        PremiumFromOrganization = premiumFromOrganization;
        // Paid personal Premium and organization Premium take precedence over the reverse trial, so a user
        // with either is not told about a trial. The date stays set after it passes, so clients can show
        // that the trial ended.
        PremiumTrialEndDate = reversePremiumTrialEnabled && !user.Premium && !premiumFromOrganization
            ? user.ReversePremiumTrialEndDate
            : null;
        Culture = user.Culture;
        TwoFactorEnabled = twoFactorEnabled;
        Key = user.Key;
        PrivateKey = user.PrivateKey;
        AccountKeys = userAccountKeysData != null ? new PrivateKeysResponseModel(userAccountKeysData) : null;
        SecurityStamp = user.SecurityStamp;
        ForcePasswordReset = user.ForcePasswordReset;
        UsesKeyConnector = user.UsesKeyConnector;
        AvatarColor = user.AvatarColor;
        CreationDate = user.CreationDate;
        VerifyDevices = user.VerifyDevices;
        Organizations = organizationsUserDetails?.Select(o => new ProfileOrganizationResponseModel(o, organizationIdsClaimingUser));
        OrganizationsNew = organizationsUserDetailsNew?.Select(o => new ProfileOrganizationResponseModel(o, organizationIdsClaimingUser));
        Providers = providerUserDetails?.Select(p => new ProfileProviderResponseModel(p));
        ProviderOrganizations =
            providerUserOrganizationDetails?.Select(po => new ProfileProviderOrganizationResponseModel(po));
    }

    public ProfileResponseModel() : base("profile")
    {
    }

    public Guid Id { get; set; }
    public string Name { get; set; }
    public string Email { get; set; }
    public bool EmailVerified { get; set; }
    public bool Premium { get; set; }
    public bool PremiumFromOrganization { get; set; }
    /// <summary>
    /// When the user's reverse Premium trial ends or ended. Null unless the reverse Premium trial feature
    /// flag is on, the user was given the trial, and the user has neither paid personal Premium nor
    /// Premium from an organization. A trial grants premium access only while this date is in the future.
    /// Whenever this is non-null, <see cref="Premium"/> is false.
    /// </summary>
    public DateTime? PremiumTrialEndDate { get; set; }
    public string Culture { get; set; }
    public bool TwoFactorEnabled { get; set; }
    public string Key { get; set; }
    [Obsolete("Use AccountKeys instead.")]
    public string PrivateKey { get; set; }
    public PrivateKeysResponseModel AccountKeys { get; set; }
    public string SecurityStamp { get; set; }
    public bool ForcePasswordReset { get; set; }
    public bool UsesKeyConnector { get; set; }
    public string AvatarColor { get; set; }
    public DateTime CreationDate { get; set; }
    public bool VerifyDevices { get; set; }
    public IEnumerable<ProfileOrganizationResponseModel> Organizations { get; set; }
    /// <summary>
    /// Organizations where the user is in the Confirmed or Accepted status.
    /// New clients should prefer this property and fall back to <see cref="Organizations"/> if absent.
    /// </summary>
    public IEnumerable<ProfileOrganizationResponseModel> OrganizationsNew { get; set; }
    public IEnumerable<ProfileProviderResponseModel> Providers { get; set; }
    public IEnumerable<ProfileProviderOrganizationResponseModel> ProviderOrganizations { get; set; }
}
