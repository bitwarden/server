namespace Bit.Core.Enums;

// Increment by 100 for each new set of events
public enum EventType : int
{
    User_LoggedIn = 1000,
    User_ChangedPassword = 1001,
    User_Updated2fa = 1002,
    User_Disabled2fa = 1003,
    User_Recovered2fa = 1004,
    User_FailedLogIn = 1005,
    User_FailedLogIn2fa = 1006,
    User_ClientExportedVault = 1007,
    User_UpdatedTempPassword = 1008,
    User_MigratedKeyToKeyConnector = 1009,
    User_RequestedDeviceApproval = 1010,
    User_TdeOffboardingPasswordSet = 1011,

    Cipher_Created = 1100,
    Cipher_Updated = 1101,
    Cipher_Deleted = 1102,
    Cipher_AttachmentCreated = 1103,
    Cipher_AttachmentDeleted = 1104,
    Cipher_Shared = 1105,
    Cipher_UpdatedCollections = 1106,
    Cipher_ClientViewed = 1107,
    Cipher_ClientToggledPasswordVisible = 1108,
    Cipher_ClientToggledHiddenFieldVisible = 1109,
    Cipher_ClientToggledCardCodeVisible = 1110,
    Cipher_ClientCopiedPassword = 1111,
    Cipher_ClientCopiedHiddenField = 1112,
    Cipher_ClientCopiedCardCode = 1113,
    Cipher_ClientAutofilled = 1114,
    Cipher_SoftDeleted = 1115,
    Cipher_Restored = 1116,
    Cipher_ClientToggledCardNumberVisible = 1117,
    Cipher_ClientToggledTOTPSeedVisible = 1118,
    Cipher_ClientCopiedBankAccountNumber = 1119,
    Cipher_ClientCopiedBankAccountPin = 1120,
    Cipher_ClientToggledBankAccountNumberVisible = 1121,
    Cipher_ClientToggledBankAccountPinVisible = 1122,
    Cipher_ClientCopiedLicenseNumber = 1123,
    Cipher_ClientToggledLicenseNumberVisible = 1124,
    Cipher_ClientCopiedPassportNumber = 1125,
    Cipher_ClientToggledPassportNumberVisible = 1126,
    Cipher_ClientCopiedSwiftCode = 1127,
    Cipher_ClientToggledSwiftCodeVisible = 1128,
    Cipher_ClientCopiedIban = 1129,
    Cipher_ClientToggledIbanVisible = 1130,
    Cipher_ClientCopiedNationalIdentificationNumber = 1131,
    Cipher_ClientToggledNationalIdentificationNumberVisible = 1132,
    Cipher_ClientHttpAuthReleased = 1133,

    Collection_Created = 1300,
    Collection_Updated = 1301,
    Collection_Deleted = 1302,

    Group_Created = 1400,
    Group_Updated = 1401,
    Group_Deleted = 1402,

    OrganizationUser_Invited = 1500,
    OrganizationUser_Confirmed = 1501,
    OrganizationUser_Updated = 1502,
    OrganizationUser_Removed = 1503, // Organization user data was deleted
    OrganizationUser_UpdatedGroups = 1504,
    OrganizationUser_UnlinkedSso = 1505,
    OrganizationUser_ResetPassword_Enroll = 1506,
    OrganizationUser_ResetPassword_Withdraw = 1507,
    OrganizationUser_AdminResetPassword = 1508,
    OrganizationUser_ResetSsoLink = 1509,
    OrganizationUser_FirstSsoLogin = 1510,
    OrganizationUser_Revoked = 1511,
    OrganizationUser_Restored = 1512,
    OrganizationUser_ApprovedAuthRequest = 1513,
    OrganizationUser_RejectedAuthRequest = 1514,
    OrganizationUser_Deleted = 1515, // Both user and organization user data were deleted
    OrganizationUser_Left = 1516,    // User voluntarily left the organization
    OrganizationUser_AutomaticallyConfirmed = 1517,
    OrganizationUser_SelfRevoked = 1518, // User self-revoked due to declining organization data ownership policy
    OrganizationUser_AdminResetTwoFactor = 1519,
    OrganizationUser_Revoked_TwoFactorNonCompliance = 1520,
    OrganizationUser_Revoked_SingleOrganizationNonCompliance = 1521,
    OrganizationUser_NotificationBannerActionClicked = 1522,
    OrganizationUser_Staged = 1523, // Member provisioned without an invitation (e.g. via SCIM / Directory Connector)
    OrganizationUser_InviteLinkAccepted = 1524, // User was accepted into an organization invite via invite link
    OrganizationUser_AdminChangedEmail = 1525, // Admin changed a member's email address
    OrganizationUser_InviteLinkConfirmed = 1526, // User was confirmed into an organization via invite link
    OrganizationUser_InviteReminderSent = 1527, // The invite reminder job sent a member a reminder email
    OrganizationUser_Reinvited = 1528, // An admin or internal resent a member's invite

    Organization_Updated = 1600,
    Organization_PurgedVault = 1601,
    Organization_ClientExportedVault = 1602,
    Organization_VaultAccessed = 1603,
    Organization_EnabledSso = 1604,
    Organization_DisabledSso = 1605,
    Organization_EnabledKeyConnector = 1606,
    Organization_DisabledKeyConnector = 1607,
    Organization_SponsorshipsSynced = 1608,
    [Obsolete("Kept for historical data. Use specific Organization_CollectionManagement events instead.")]
    Organization_CollectionManagement_Updated = 1609,
    Organization_CollectionManagement_LimitCollectionCreationEnabled = 1610,
    Organization_CollectionManagement_LimitCollectionCreationDisabled = 1611,
    Organization_CollectionManagement_LimitCollectionDeletionEnabled = 1612,
    Organization_CollectionManagement_LimitCollectionDeletionDisabled = 1613,
    Organization_CollectionManagement_LimitItemDeletionEnabled = 1614,
    Organization_CollectionManagement_LimitItemDeletionDisabled = 1615,
    Organization_CollectionManagement_AllowAdminAccessToAllCollectionItemsEnabled = 1616,
    Organization_CollectionManagement_AllowAdminAccessToAllCollectionItemsDisabled = 1617,
    Organization_ItemOrganization_Accepted = 1618,
    Organization_ItemOrganization_Declined = 1619,
    Organization_AutoConfirmEnabled_Admin = 1620,
    Organization_AutoConfirmDisabled_Admin = 1621,
    Organization_AutoConfirmEnabled_Portal = 1622,
    Organization_AutoConfirmDisabled_Portal = 1623,
    Organization_InviteLinkCreated = 1624, // Admin generated an organization invite link
    Organization_InviteLinkDomainsEdited = 1625, // Admin edited the domains of an organization invite link
    Organization_InviteLinkDeleted = 1626, // Admin deleted an organization invite link
    Organization_InviteLinkClientCopied = 1627, // Admin copied an organization invite link (client-side event)
    Organization_InviteLinkRefreshed = 1628, // Admin refreshed an organization invite link
    Organization_InviteLinkConfirmEnabled = 1629, // Admin enabled automatic confirmation for an organization invite link
    Organization_InviteLinkConfirmDisabled = 1630, // Admin disabled automatic confirmation for an organization invite link

    Policy_Updated = 1700,

    ProviderUser_Invited = 1800,
    ProviderUser_Confirmed = 1801,
    ProviderUser_Updated = 1802,
    ProviderUser_Removed = 1803,
    // The row cannot carry a value, so the new role is encoded in the type (as Organization_CollectionManagement_* does).
    ProviderUser_RoleChangedToProviderAdmin = 1804,
    ProviderUser_RoleChangedToServiceUser = 1805,
    ProviderUser_Reinvited = 1806,
    ProviderUser_Accepted = 1807,
    // 1808-1810 reserved for PM-44611; not emitted until provider members can be revoked or leave.
    ProviderUser_Revoked = 1808,
    ProviderUser_Restored = 1809,
    ProviderUser_Left = 1810,

    ProviderOrganization_Created = 1900,
    ProviderOrganization_Added = 1901,
    ProviderOrganization_Removed = 1902,
    ProviderOrganization_VaultAccessed = 1903,
    ProviderOrganization_Deleted = 1904,
    ProviderOrganization_NameChanged = 1905,
    ProviderOrganization_SeatsChanged = 1906,
    ProviderOrganization_PlanChanged = 1907, // reserved for PM-44611; not emitted until plan changes become a portal action
    ProviderOrganization_LicenseDownloaded = 1908,
    // Provider-side copies of actions a provider user takes inside a client organization (PM-44611).
    ProviderOrganization_PolicyUpdated = 1909,
    ProviderOrganization_UserInvited = 1910,
    ProviderOrganization_UserRemoved = 1911,
    ProviderOrganization_UserRoleChangedToOwner = 1912,
    ProviderOrganization_UserRoleChangedToAdmin = 1913,
    ProviderOrganization_UserRoleChangedToUser = 1914,
    ProviderOrganization_UserRoleChangedToCustom = 1915,
    ProviderOrganization_UserAccountRecovered = 1916,

    OrganizationDomain_Added = 2000,
    OrganizationDomain_Removed = 2001,
    OrganizationDomain_Verified = 2002,
    OrganizationDomain_NotVerified = 2003,

    Secret_Retrieved = 2100,
    Secret_Created = 2101,
    Secret_Edited = 2102,
    Secret_Deleted = 2103,
    Secret_Permanently_Deleted = 2104,
    Secret_Restored = 2105,

    Project_Retrieved = 2200,
    Project_Created = 2201,
    Project_Edited = 2202,
    Project_Deleted = 2203,

    ServiceAccount_UserAdded = 2300,
    ServiceAccount_UserRemoved = 2301,
    ServiceAccount_GroupAdded = 2302,
    ServiceAccount_GroupRemoved = 2303,
    ServiceAccount_Created = 2304,
    ServiceAccount_Deleted = 2305,

    PhishingBlocker_SiteAccessed = 2400,
    PhishingBlocker_SiteExited = 2401,
    PhishingBlocker_Bypassed = 2402,

    Send_Created_Text = 2500,
    Send_Created_Text_WithEmailVerification = 2501,
    Send_Created_Text_WithPasswordProtection = 2502,
    Send_Created_File = 2503,
    Send_Created_File_WithEmailVerification = 2504,
    Send_Created_File_WithPasswordProtection = 2505,
    Send_Edited_Text = 2506,
    Send_Edited_File = 2507,
    Send_Deleted_Text = 2508,
    Send_Deleted_File = 2509,
    Send_Accessed_Text = 2510,
    Send_Accessed_File = 2511,
    Send_PolicyDisabled = 2512,
    Send_PolicyEnabled = 2513,
    Send_Created_Item = 2514,
    Send_Edited_Item = 2515,
    Send_Deleted_Item = 2516,
    Send_Accessed_Item = 2517,

    // PAM: the AccessAuditEventKind outcomes worth surfacing organization-wide. The PAM audit store keeps the full
    // trail.
    Pam_AccessRequest_Submitted = 2600,
    Pam_AccessRequest_Approved = 2601,
    Pam_AccessRequest_Denied = 2602,
    Pam_AccessLease_Activated = 2603,
    Pam_AccessLease_Revoked = 2604,
    // Appended rather than grouped above, since the values are persisted.
    Pam_AccessRequest_Cancelled = 2605,
    Pam_AccessLease_Extended = 2606,
    Pam_AccessLease_Expired = 2607,
    Pam_AccessLease_ActivationRejected = 2608,
    // Rule events carry no subject id: a rule governs many collections, and dbo.Event has no column for the rule.
    Pam_AccessRule_Created = 2609,
    Pam_AccessRule_Updated = 2610,
    Pam_AccessRule_Deleted = 2611,
    Pam_Rotation_Succeeded = 2612,
    Pam_Rotation_Failed = 2613,
    Pam_AccessRequest_SubmissionRejected = 2614,

    // Events on the provider itself (billing and settings), PM-44611.
    Provider_Updated = 2700,
    Provider_BillingEmailUpdated = 2701,
    Provider_PaymentMethodUpdated = 2702,
    Provider_TaxInformationUpdated = 2703,
    Provider_PaymentFailed = 2704,
    Provider_InvoiceDownloaded = 2705,
    Provider_EventsExported = 2706,
}
