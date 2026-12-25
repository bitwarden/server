namespace Bit.Core.AdminConsole.Enums;

/// <summary>
/// The enterprise policies an organization can apply to its members.
/// Each policy type corresponds to a setting or collection of settings that affect app behavior.
/// </summary>
/// <remarks>
/// The Seeder accepts these member names in its presets and its <c>--policy</c> option. If you rename one, update
/// the names used under <c>util/Seeder</c> and <c>util/SeederUtility</c>.
/// </remarks>
public enum PolicyType : byte
{
    TwoFactorAuthentication = 0,
    MasterPassword = 1,
    PasswordGenerator = 2,
    SingleOrg = 3,
    RequireSso = 4,
    OrganizationDataOwnership = 5,
    // Deprecated: superseded by SendControls (21)
    [Obsolete]
    DisableSend = 6,
    // Deprecated: superseded by SendControls (21)
    [Obsolete]
    SendOptions = 7,
    ResetPassword = 8,
    MaximumVaultTimeout = 9,
    DisablePersonalVaultExport = 10,
    ActivateAutofill = 11,
    AutomaticAppLogIn = 12,
    FreeFamiliesSponsorshipPolicy = 13,
    RemoveUnlockWithPin = 14,
    RestrictedItemTypesPolicy = 15,
    UriMatchDefaults = 16,
    AutotypeDefaultSetting = 17,
    AutomaticUserConfirmation = 18,
    BlockClaimedDomainAccountCreation = 19,
    OrganizationUserNotification = 20,
    /// <summary>
    /// Supersedes DisableSend (6) and SendOptions (7)
    /// </summary>
    SendControls = 21,
    FillAssist = 22,
    AutotypeGaPolicy = 23,
}

public static class PolicyTypeExtensions
{
    /// <summary>
    /// Returns the name of the policy for display to the user.
    /// Do not include the word "policy" in the return value.
    /// Keep these in sync with the policy titles shown in the web client's Admin Console.
    /// </summary>
    /// <param name="type">The policy type.</param>
    /// <param name="useVfo1Terminology">
    /// Whether the <see cref="FeatureFlagKeys.VFO1Foundation"/> feature flag is enabled. Some policies are
    /// displayed under different names when it is.
    /// </param>
    public static string GetName(this PolicyType type, bool useVfo1Terminology)
    {
        return type switch
        {
            PolicyType.TwoFactorAuthentication => "Require two-step login",
            PolicyType.MasterPassword => "Master password requirements",
            PolicyType.PasswordGenerator => "Password generator",
            PolicyType.SingleOrg => useVfo1Terminology ? "Single organization membership" : "Single organization",
            PolicyType.RequireSso => useVfo1Terminology ? "Require SSO" : "Require single sign-on (SSO)",
            PolicyType.OrganizationDataOwnership => useVfo1Terminology ? "Centralized organization ownership" : "Centralize organization ownership",
            PolicyType.DisableSend => "Remove Send",
            PolicyType.SendOptions => "Send options",
            PolicyType.ResetPassword => "Account recovery administration",
            PolicyType.MaximumVaultTimeout => "Session timeout",
            PolicyType.DisablePersonalVaultExport => "Remove export",
            PolicyType.ActivateAutofill => "Enable autofill on page load",
            PolicyType.AutomaticAppLogIn => "Automatic login with SSO",
            PolicyType.FreeFamiliesSponsorshipPolicy => useVfo1Terminology ? "Remove Sponsored Families Plan" : "Remove sponsored Families plan",
            PolicyType.RemoveUnlockWithPin => useVfo1Terminology ? "Remove unlock with PIN" : "Remove Unlock with PIN",
            PolicyType.RestrictedItemTypesPolicy => "Remove card item type",
            PolicyType.UriMatchDefaults => "Default URI match detection",
            PolicyType.AutotypeDefaultSetting => "Desktop autotype default setting",
            PolicyType.AutotypeGaPolicy => "Desktop app autofill",
            PolicyType.AutomaticUserConfirmation => "Automatic user confirmation",
            PolicyType.BlockClaimedDomainAccountCreation => "Block account creation for claimed domains",
            PolicyType.OrganizationUserNotification => "Vault banner",
            PolicyType.SendControls => "Manage Send and share",
            PolicyType.FillAssist => "Activate fill assist",
        };
    }
}
