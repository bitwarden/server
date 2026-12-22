IF COL_LENGTH('[dbo].[User]', 'ReversePremiumTrialGroup') IS NULL
BEGIN
    ALTER TABLE [dbo].[User]
        ADD [ReversePremiumTrialGroup] TINYINT NULL;
END
GO

IF COL_LENGTH('[dbo].[User]', 'ReversePremiumTrialEndDate') IS NULL
BEGIN
    ALTER TABLE [dbo].[User]
        ADD [ReversePremiumTrialEndDate] DATETIME2(7) NULL;
END
GO

-- Update UserView to include the reverse Premium trial columns
CREATE OR ALTER VIEW [dbo].[UserView]
AS
SELECT
    [Id],
    [Name],
    [Email],
    [EmailVerified],
    [MasterPassword],
    [MasterPasswordHint],
    [Culture],
    [SecurityStamp],
    [TwoFactorProviders],
    [TwoFactorRecoveryCode],
    [EquivalentDomains],
    [ExcludedGlobalEquivalentDomains],
    [AccountRevisionDate],
    [Key],
    [PublicKey],
    [PrivateKey],
    [Premium],
    [PremiumExpirationDate],
    [RenewalReminderDate],
    [Storage],
    COALESCE([MaxStorageGbIncreased], [MaxStorageGb]) AS [MaxStorageGb],
    [Gateway],
    [GatewayCustomerId],
    [GatewaySubscriptionId],
    [ReferenceData],
    [LicenseKey],
    [ApiKey],
    [Kdf],
    [KdfIterations],
    [KdfMemory],
    [KdfParallelism],
    [CreationDate],
    [RevisionDate],
    [ForcePasswordReset],
    [UsesKeyConnector],
    [FailedLoginCount],
    [LastFailedLoginDate],
    [AvatarColor],
    [LastPasswordChangeDate],
    [LastKdfChangeDate],
    [LastKeyRotationDate],
    [LastEmailChangeDate],
    [VerifyDevices],
    [SecurityState],
    [SecurityVersion],
    [SignedPublicKey],
    [V2UpgradeToken],
    [MasterPasswordSalt],
    [LastApiKeyRotationDate],
    [UserKeyId],
    [ReversePremiumTrialGroup],
    [ReversePremiumTrialEndDate]
FROM
    [dbo].[User]
GO

-- Refresh views that depend on [dbo].[User]
EXEC sp_refreshview N'[dbo].[EmergencyAccessDetailsView]';
EXEC sp_refreshview N'[dbo].[OrganizationUserUserDetailsView]';
EXEC sp_refreshview N'[dbo].[ProviderUserUserDetailsView]';
EXEC sp_refreshview N'[dbo].[UserEmailDomainView]';
EXEC sp_refreshview N'[dbo].[UserPremiumAccessView]';
GO
